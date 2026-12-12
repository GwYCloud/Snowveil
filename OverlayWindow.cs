using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using static ZenSnow.Native;

namespace ZenSnow;

/// <summary>
/// 全屏透明覆盖层：点击穿透、不抢焦点、置顶，用 UpdateLayeredWindow 推逐像素 alpha 位图。
/// </summary>
internal sealed partial class OverlayWindow : Form
{
    private readonly SnowField _field;
    private readonly System.Windows.Forms.Timer _maintenanceTimer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _lastTick;
    private GpuRenderer? _gpu;
    // The composition host failed cross-process input in real use. Keep that path
    // disabled until an independent input-routing test covers it.
    private bool _useGpu;
    private IntPtr _windowHandle;
    public string RendererName => _gpu != null ? "GPU · DirectComposition" : "GDI · 鼠标穿透";

    /// <summary>
    /// GDI compatibility buffers use physical pixels. UpdateLayeredWindow does not scale them.
    /// </summary>
    private const double RenderScale = 1.0;

    private int _bmpW;
    private int _bmpH;

    // 渲染跑在自己的线程上：WinForms Timer 精度只有 15ms 左右，
    // 30 帧实际只能跑到 21 帧，50 帧更别提了。
    private Thread? _renderThread;
    private volatile bool _renderRunning;
    private double _frameInterval = 1.0 / 50.0;

    private IntPtr _memDc;
    private IntPtr _dib;
    private IntPtr _oldBitmap;
    private IntPtr _bits;
    private int _width;
    private int _height;
    private int _originX;
    private int _originY;

    private readonly byte[][] _sprites;
    private readonly byte[][] _smoothSprites;
    private const int SpriteRotations = 12;
    private const int SubpixelPhases = 4;
    private readonly int[] _spriteSizes;

    // 上一帧每片雪花占的方块，用来只擦这些区域而不是整屏重清
    private readonly List<FlakeRect> _lastRects = new(1024);
    private volatile bool _needFullClear = true;

    private readonly record struct FlakeRect(int X, int Y, int Width, int Height);

    private volatile bool _hiddenForFullscreen;
    private long _nextFullscreenCheck;
    private long _nextTopmostKick;
    private long _nextDiag;
    private int _frameCount;
    private double _frameMsSum;
    private double _lastDiagSeconds;
    private int _renderFailures;
    private volatile bool _disposed;
    private volatile bool _snowVisible = true;
    private bool _loggedFirstFrame;
    private volatile bool _refreshRequested;
    private volatile bool _suspended;
    private volatile bool _sessionLocked;

    public OverlayWindow(SnowField field)
    {
        _field = field;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.Black;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = false;
        Text = "Snowveil Overlay";

        SetStyle(ControlStyles.Opaque, true);
        SetStyle(ControlStyles.UserPaint, true);

        var srcSizes = SnowField.SpriteSizes;
        _spriteSizes = new int[srcSizes.Length];
        for (int i = 0; i < srcSizes.Length; i++)
            _spriteSizes[i] = Math.Max(2, (int)Math.Round(srcSizes[i] * RenderScale));
        _sprites = new byte[_spriteSizes.Length * SnowflakeArtwork.FamilyCount][];
        for (int shape = 0; shape < SnowflakeArtwork.FamilyCount; shape++)
            for (int i = 0; i < _spriteSizes.Length; i++)
                _sprites[shape * _spriteSizes.Length + i] = MakeSprite(_spriteSizes[i], shape);
        _smoothSprites = MakeSmoothSpriteCache();

        _maintenanceTimer = new System.Windows.Forms.Timer { Interval = 100 };
        _maintenanceTimer.Tick += (_, _) => MaintenanceTick();
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.PowerModeChanged += OnPowerChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            cp.ExStyle |= _useGpu ? WS_EX_NOREDIRECTIONBITMAP : WS_EX_LAYERED;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    public event Action<int>? HotkeyPressed;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _windowHandle = Handle;
        _field.SetOwnHwnd(Handle);
        CreateSurface();
        PlaceOverFullScreen();
        // Ctrl+Alt+F9 显示/隐藏，Ctrl+Alt+F10 退出
        RegisterHotKey(Handle, 1, MOD_CONTROL | MOD_ALT, 0x78);
        RegisterHotKey(Handle, 2, MOD_CONTROL | MOD_ALT, 0x79);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // 位图由 UpdateLayeredWindow 推送，这里什么都不画
    }

    protected override void OnPaint(PaintEventArgs e) { }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            HotkeyPressed?.Invoke(m.WParam.ToInt32());
            return;
        }
        if (m.Msg is 0x007E or 0x02E0) // WM_DISPLAYCHANGE / WM_DPICHANGED
            _refreshRequested = true;
        // 不抢焦点、不接收鼠标
        if (m.Msg == 0x0021) // WM_MOUSEACTIVATE
        {
            m.Result = (IntPtr)3; // MA_NOACTIVATE
            return;
        }
        if (m.Msg == 0x0084) // WM_NCHITTEST
        {
            m.Result = (IntPtr)(-1); // HTTRANSPARENT
            return;
        }
        base.WndProc(ref m);
    }

    private void CreateSurface()
    {
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (vw <= 0 || vh <= 0) return;

        _originX = vx;
        _originY = vy;
        _width = vw;
        _height = vh;
        _bmpW = Math.Max(1, (int)Math.Round(vw * RenderScale));
        _bmpH = Math.Max(1, (int)Math.Round(vh * RenderScale));
        _field.SetBounds(vw, vh, vx, vy, Screen.AllScreens.Select(s => s.Bounds).ToArray());
        if (_useGpu)
        {
            try
            {
                _gpu = new GpuRenderer(_windowHandle, vw, vh);
                // A uniform layered host lets the OS ignore this entire window for
                // hit testing. DComp still draws the per-pixel-alpha GPU content.
                var style = GetWindowLongPtr(_windowHandle, GWL_EXSTYLE).ToInt64();
                SetWindowLongPtr(_windowHandle, GWL_EXSTYLE,
                    new IntPtr(style | WS_EX_LAYERED));
                SetLayeredWindowAttributes(_windowHandle, 0, 255, 2);
                Log.Info($"renderer=GPU DirectComposition {vw}x{vh}");
                return;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                _useGpu = false;
                var style = GetWindowLongPtr(_windowHandle, GWL_EXSTYLE).ToInt64();
                SetWindowLongPtr(_windowHandle, GWL_EXSTYLE,
                    new IntPtr((style & ~WS_EX_NOREDIRECTIONBITMAP) | WS_EX_LAYERED));
                Log.Info("renderer=GDI fallback");
            }
        }

        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = _bmpW,
                biHeight = -_bmpH,          // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BI_RGB,
                biSizeImage = _bmpW * _bmpH * 4,
            },
        };

        IntPtr screenDc = GetDC(IntPtr.Zero);
        try
        {
            _memDc = CreateCompatibleDC(screenDc);
            _dib = CreateDIBSection(screenDc, ref bmi, DIB_RGB_COLORS, out _bits, IntPtr.Zero, 0);
            if (_dib != IntPtr.Zero)
                _oldBitmap = SelectObject(_memDc, _dib);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }

    }

    private void PlaceOverFullScreen()
    {
        if (!IsHandleCreated || _width <= 0) return;
        SetWindowPos(Handle, HWND_TOPMOST, _originX, _originY, _width, _height,
            SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public void Start()
    {
        _lastTick = _clock.Elapsed.TotalSeconds;
        _frameInterval = 1.0 / Math.Clamp(_field.Settings.Fps, 15, 120);

        // 先把第一帧推上去再显示，避免起始那一瞬间露出黑色底窗
        var _ = Handle;
        if (ShouldHideForFullscreen())
            ApplyFullscreenVisibility(true);
        else
        {
            _field.Update(0.001);
            PushFrame();
            if (!Visible) Show();
            PlaceOverFullScreen();
        }
        VerifyInputStyles();
        Log.Info($"renderer={RendererName} inputStyles=verified");

        _renderRunning = true;
        _renderThread = new Thread(RenderLoop)
        {
            IsBackground = true,
            Name = "Snowveil.Render",
            Priority = ThreadPriority.Normal,
        };
        _renderThread.Start();

        _maintenanceTimer.Start();
    }

    /// <summary>独立渲染循环：用 Stopwatch 卡时间，不受 WinForms 消息循环抖动影响。</summary>
    private void RenderLoop()
    {
        // A high-resolution kernel timer sleeps right up to the next frame instead
        // of burning the last 1–2ms in SpinWait on every frame.
        IntPtr frameTimer = CreateWaitableTimerExW(IntPtr.Zero, null, 2, 0x1F0003);
        var sw = Stopwatch.StartNew();
        double next = sw.Elapsed.TotalSeconds;
        double last = next;
        double averageCost = 0;

        try
        {
        while (_renderRunning)
        {
            double now = sw.Elapsed.TotalSeconds;
            double wait = next - now;

            if (wait > 0.0002 && frameTimer != IntPtr.Zero)
            {
                long due = -(long)(wait * 10_000_000);
                if (SetWaitableTimer(frameTimer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                {
                    WaitForSingleObject(frameTimer, 100);
                    continue;
                }
            }
            if (wait > 0.0015)
            {
                Thread.Sleep((int)(wait * 1000) - 1);
                continue;
            }
            if (wait > 0)
            {
                Thread.SpinWait(300);
                continue;
            }

            double dt = now - last;
            last = now;

            double began = sw.Elapsed.TotalSeconds;
            try
            {
                RenderTick(dt);
                _renderFailures = 0;
            }
            catch (Exception ex)
            {
                if (_renderFailures++ == 0) Log.Error(ex);
                if (_gpu != null && _renderFailures == 1)
                {
                    try
                    {
                        _gpu.Dispose();
                        _gpu = new GpuRenderer(_windowHandle, _width, _height);
                        Log.Info("GPU renderer recovered");
                    }
                    catch (Exception recoveryError)
                    {
                        Log.Error(recoveryError);
                    }
                }
                // Avoid a tight exception/logging loop if a device cannot recover.
                if (_renderFailures >= 3)
                {
                    _renderRunning = false;
                    BeginInvoke(new Action(() =>
                    {
                        Hide();
                        HotkeyPressed?.Invoke(3);
                    }));
                }
            }
            double cost = sw.Elapsed.TotalSeconds - began;
            averageCost = LerpCost(averageCost, cost, 1 - Math.Exp(-dt / 0.25));
            double interval = FrameInterval(_frameInterval, averageCost);
            next += interval;
            // Yield only when measured work exhausts the frame budget. Moving a
            // window no longer forces a well-performing desktop down to 30fps.
            if (next < sw.Elapsed.TotalSeconds - interval)
                next = sw.Elapsed.TotalSeconds + interval;
        }
        }
        finally
        {
            if (frameTimer != IntPtr.Zero) CloseHandle(frameTimer);
        }
    }

    private void RenderTick(double dt)
    {
        if (_disposed || !_snowVisible || _hiddenForFullscreen || _suspended || _sessionLocked) return;

        long t0 = Stopwatch.GetTimestamp();
        _field.Update(dt);
        PushFrame();
        long t1 = Stopwatch.GetTimestamp();
        RecordFrameMeasurement(dt, (t1 - t0) / (double)Stopwatch.Frequency);
        _frameMsSum += (t1 - t0) * 1000.0 / Stopwatch.Frequency;
        _frameCount++;
    }

    public void ApplySettings()
    {
        _frameInterval = 1.0 / Math.Clamp(_field.Settings.Fps, 15, 120);
    }

    public void SetSnowVisible(bool visible)
    {
        _snowVisible = visible;
        if (!IsHandleCreated) return;
        if (visible && !_hiddenForFullscreen && !_suspended && !_sessionLocked)
        {
            _needFullClear = true;
            Show();
            PlaceOverFullScreen();
        }
        else
        {
            Hide();
        }
    }

    /// <summary>低频维护：全屏让路、置顶、诊断。跑在 UI 线程上。</summary>
    private void MaintenanceTick()
    {
        if (_disposed) return;
        VerifyInputStyles();
        if (_suspended || _sessionLocked)
        {
            Hide();
            return;
        }
        if (_refreshRequested)
        {
            _refreshRequested = false;
            try { RefreshDesktop(); }
            catch (Exception ex)
            {
                Hide();
                _renderRunning = false;
                _snowVisible = false;
                Log.Error(ex);
                HotkeyPressed?.Invoke(3);
            }
        }

        if (!_loggedFirstFrame)
        {
            _loggedFirstFrame = true;
            if (Environment.GetEnvironmentVariable("ZENSNOW_DIAG") == "1")
                Log.Info("first frame");
        }

        // 全屏应用 / 演示 / 游戏时让路
        ApplyFullscreenVisibility(ShouldHideForFullscreen());
        if (_hiddenForFullscreen) return;

        // 任务栏重绘时会重新进入 topmost band，保持短间隔回钉以免它
        // 暂时遮住穿过右侧任务栏边缘的飘雪。
        // 例外：上面压着的是 Folia 的「任务栏抽屉歌词」时不动它，让歌词稳定压着雪。
        long tick = Environment.TickCount64;
        if (tick >= _nextTopmostKick)
        {
            // Explorer can reorder the taskbar in response to tray/flyout
            // changes. Reassert the overlay's position frequently enough that
            // snow crossing the taskbar edge is not hidden for seconds.
            _nextTopmostKick = tick + 100;
            if (Visible && !FoliaDrawerAbove())
            {
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }

        if (tick >= _nextDiag && _nextDiag != 0)
        {
            _nextDiag = tick + 5000;
            // 诊断输出只在排查时打开，平时不写日志
            if (Environment.GetEnvironmentVariable("ZENSNOW_DIAG") == "1")
            {
                int fc = _frameCount;
                double ms = _frameMsSum;
                _frameCount = 0;
                _frameMsSum = 0;
                Log.Info(_field.Describe());
                double seconds = _clock.Elapsed.TotalSeconds;
                double elapsed = seconds - _lastDiagSeconds;
                _lastDiagSeconds = seconds;
                Log.Info($"renderer={RendererName} fps={fc / Math.Max(elapsed, 0.001):F1} frameMs={ms / Math.Max(fc, 1):F2}");
            }
        }
        else if (_nextDiag == 0)
        {
            _nextDiag = tick + 5000;
            _lastDiagSeconds = _clock.Elapsed.TotalSeconds;
            _frameCount = 0;
            _frameMsSum = 0;
        }
    }

    /// <summary>
    /// 置顶链上（往上数最多 8 层）是不是压着 Folia 的任务栏抽屉歌词。
    /// 是的话这次就不抢置顶，让歌词稳定待在雪上面。
    /// </summary>
    private bool FoliaDrawerAbove()
    {
        if (!IsHandleCreated) return false;
        IntPtr current = Handle;
        for (int i = 0; i < 8; i++)
        {
            current = GetWindow(current, GW_HWNDPREV);
            if (current == IntPtr.Zero) return false;
            if (!IsWindowVisible(current)) continue;
            var buffer = new char[160];
            int length = GetWindowTextW(current, buffer, buffer.Length);
            if (length <= 0) continue;
            var title = new string(buffer, 0, Math.Min(length, buffer.Length));
            if (title.Contains("Taskbar Lyrics", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private void VerifyInputStyles()
    {
        if (!IsHandleCreated) return;
        long exStyle = GetWindowLongPtr(_windowHandle, GWL_EXSTYLE).ToInt64();
        const int inputFlags = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE;
        if ((exStyle & inputFlags) == inputFlags
            && (_gpu != null || (exStyle & WS_EX_NOREDIRECTIONBITMAP) == 0))
            return;
        // Fail open: an invalid host must disappear instead of covering the desktop.
        Hide();
        _snowVisible = false;
        _renderRunning = false;
        throw new InvalidOperationException($"Snow overlay input styles changed: 0x{exStyle:X}; overlay hidden.");
    }

    private bool ShouldHideForFullscreen()
    {
        if (!_field.Settings.AutoHideFullscreen) return false;

        long tick = Environment.TickCount64;
        if (tick < _nextFullscreenCheck) return _hiddenForFullscreen;
        _nextFullscreenCheck = tick + 100;

        // A small foreground window does not end the fullscreen scene behind
        // it. Inspect the visible top-level scene, not just the active HWND.
        bool fullscreen = DetectFullscreenScene();

        if (fullscreen && !_hiddenForFullscreen)
            Log.Info("fullscreen scene detected");
        return fullscreen;
    }

    internal void ApplyFullscreenVisibility(bool fullscreen)
    {
        if (fullscreen)
        {
            _hiddenForFullscreen = true;
            Hide();
            return;
        }
        if (!_hiddenForFullscreen) return;
        _hiddenForFullscreen = false;
        _needFullClear = true;
        if (_snowVisible && !_suspended && !_sessionLocked)
        {
            Show();
            PlaceOverFullScreen();
        }
    }

    internal bool HiddenForFullscreen => _hiddenForFullscreen;

    internal bool DetectFullscreenScene(IEnumerable<IntPtr>? candidates = null)
    {
        if (candidates != null) return candidates.Any(DetectFullscreenWindow);
        bool fullscreen = false;
        EnumWindows((window, _) =>
        {
            if (!DetectFullscreenWindow(window)) return true;
            fullscreen = true;
            return false;
        }, IntPtr.Zero);
        return fullscreen;
    }

    internal bool DetectFullscreenWindow(IntPtr fg)
    {
        if (fg == IntPtr.Zero || fg == _windowHandle) return false;
        fg = GetAncestor(fg, GA_ROOT);
        if (fg == IntPtr.Zero || fg == _windowHandle || !IsWindowVisible(fg) || IsIconic(fg)) return false;
        if ((GetWindowLongPtr(fg, GWL_EXSTYLE).ToInt64() & WS_EX_TRANSPARENT) != 0) return false;
        if (DwmGetWindowAttribute(fg, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        string cls = WindowClassName(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            || _field.IsShellWindow(fg) || SnowField.IsDecorativeOverlay(fg)) return false;
        if (!TryGetWindowBounds(fg, out var r)) return false;
        return CoversFullscreen(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), Screen.FromHandle(fg).Bounds);
    }

    internal void WriteFullscreenDiagnostics()
    {
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window) || !TryGetWindowBounds(window, out var r)) return true;
            if (!CoversFullscreen(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), Screen.FromHandle(window).Bounds)) return true;
            GetWindowThreadProcessId(window, out int pid);
            string name;
            try { using var process = Process.GetProcessById(pid); name = process.ProcessName; }
            catch { name = "exited"; }
            Log.Info($"FULLSCREEN CANDIDATE: process={name} class={WindowClassName(window)}"
                + $" eligible={DetectFullscreenWindow(window)} transparent={(GetWindowLongPtr(window, GWL_EXSTYLE).ToInt64() & WS_EX_TRANSPARENT) != 0}");
            return true;
        }, IntPtr.Zero);
    }

    internal static bool CoversFullscreen(Rectangle window, Rectangle display)
    {
        // DWM frame bounds can differ by a few physical pixels at mixed DPI.
        const int tolerance = 3;
        return window.Left <= display.Left + tolerance && window.Top <= display.Top + tolerance
            && window.Right >= display.Right - tolerance && window.Bottom >= display.Bottom - tolerance;
    }

    private static bool TryGetWindowBounds(IntPtr h, out RECT r)
    {
        if (DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf<RECT>()) == 0)
            return true;
        return GetWindowRect(h, out r);
    }

    private static string WindowClassName(IntPtr h)
    {
        var buf = new char[256];
        int n = Native.GetClassNameW(h, buf, buf.Length);
        return n > 0 ? new string(buf, 0, n) : string.Empty;
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => _refreshRequested = true;

    private void OnPowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) _suspended = true;
        else if (e.Mode == PowerModes.Resume)
        {
            _suspended = false;
            _refreshRequested = true;
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock) _sessionLocked = true;
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            _sessionLocked = false;
            _refreshRequested = true;
        }
    }

    // Called on the UI thread only. Native buffers are never replaced while rendering.
    internal void RefreshDesktop()
    {
        _renderRunning = false;
        if (_renderThread != null && !_renderThread.Join(2000))
            throw new TimeoutException("Renderer did not stop for a display refresh.");
        Hide();
        ReleaseSurface();
        _lastRects.Clear();
        _needFullClear = true;
        CreateSurface();
        _nextFullscreenCheck = 0;
        _field.Update(0.001);
        PushFrame();
        VerifyInputStyles();
        if (_snowVisible && !_hiddenForFullscreen && !_suspended && !_sessionLocked)
        {
            Show();
            PlaceOverFullScreen();
        }
        _renderRunning = true;
        _renderThread = new Thread(RenderLoop) { IsBackground = true, Name = "Snowveil.Render" };
        _renderThread.Start();
        Log.Info($"Desktop refreshed: {_width}x{_height}, displays={Screen.AllScreens.Length}");
    }

    internal void CheckResumeRecovery()
    {
        OnPowerChanged(this, new PowerModeChangedEventArgs(PowerModes.Suspend));
        MaintenanceTick();
        if (Visible) throw new InvalidOperationException("Snow overlay remained visible on simulated suspend.");
        OnPowerChanged(this, new PowerModeChangedEventArgs(PowerModes.Resume));
        MaintenanceTick();
        if (!_renderRunning || _suspended || !Visible)
            throw new InvalidOperationException("Snow overlay did not recover on simulated resume.");
        Log.Info("LIFECYCLE PASS: simulated suspend/resume uses production handlers; real sleep not performed");
    }

    private void ReleaseSurface()
    {
        _gpu?.Dispose();
        _gpu = null;
        if (_oldBitmap != IntPtr.Zero && _memDc != IntPtr.Zero)
            SelectObject(_memDc, _oldBitmap);
        if (_dib != IntPtr.Zero) DeleteObject(_dib);
        if (_memDc != IntPtr.Zero) DeleteDC(_memDc);
        _dib = _oldBitmap = _memDc = _bits = IntPtr.Zero;
    }

    private unsafe void PushFrame()
    {
        if (_gpu != null)
        {
            _gpu.Draw(_field);
            return;
        }
        if (_bits == IntPtr.Zero || _width <= 0) return;

        int w = _bmpW;
        int h = _bmpH;
        uint* dst = (uint*)_bits;

        // 只擦上一帧雪花占过的区域；整屏只清一次
        if (_needFullClear)
        {
            NativeMemory.Clear(dst, (nuint)((long)w * h * 4));
            _needFullClear = false;
        }
        else
        {
            foreach (var r in _lastRects)
                ClearRect(dst, w, h, r);
        }
        _lastRects.Clear();

        var settings = _field.Settings;
        double opacity = settings.Opacity;
        var style = settings.Style;
        double shapeMix = settings.ShapeMixPercent;
        var flakes = _field.Flakes;
        Span<RectangleF> pieces = stackalloc RectangleF[64];
        for (int i = 0; i < flakes.Length; i++)
        {
            ref readonly var f = ref flakes[i];
            if (f.State is FlakeState.Settling or FlakeState.Inactive) continue;
            int idx = f.SpriteIndex;
            if ((uint)idx >= (uint)_spriteSizes.Length) continue;

            double alpha = f.BaseAlpha * opacity;
            if (f.LooseSnow && f.SettleLife > 0)
            {
                double t = f.SettleTime / Math.Max(f.SettleLife, 0.001);
                if (t > 0.5)
                {
                    double fade = 1.0 - (t - 0.5) / 0.5;
                    if (fade <= 0) continue;
                    alpha *= fade;
                }
            }
            if (alpha <= 0.005) continue;
            int family = SpriteFamily(style, f.SwayPhase, shapeMix);
            if (family >= SnowflakeArtwork.FirstFamily)
                idx = HandDrawnSizeIndex(f.Size, _spriteSizes);
            Surface? foregroundPlane = SnowField.SnowPlane(in f);
            int rotation = family == 0 ? 0 : ((int)Math.Floor(f.Rotation * SpriteRotations / (2 * Math.PI)) % SpriteRotations
                + SpriteRotations) % SpriteRotations;
            if (f.LooseSnow && f.FlightAge < 0.8 && f.Vx * f.Vx + f.Vy * f.Vy > 220 * 220)
            {
                double dx = Math.Clamp(f.Vx * 0.009, -6, 6);
                double dy = Math.Clamp(f.Vy * 0.009, -6, 6);
                DrawSnowSprite(dst, w, h, f.X - dx, f.Y - dy, idx, family, rotation, alpha * 0.12, pieces, foregroundPlane);
                DrawSnowSprite(dst, w, h, f.X - dx * 0.5, f.Y - dy * 0.5, idx, family, rotation, alpha * 0.20, pieces, foregroundPlane);
            }
            DrawSnowSprite(dst, w, h, f.X, f.Y, idx, family, rotation, alpha, pieces, foregroundPlane);
        }
        var surfaces = _field.Surfaces;
        foreach (var support in surfaces)
        {
            if (!support.Alive) continue;
            for (int i = 0; i < support.SnowHeights.Length; i++)
            {
                float height = support.SnowHeights[i];
                if (height < 0.08f) continue;
                float x = support.Left + i * Surface.SnowStep;
                float width = Math.Min(Surface.SnowStep, support.Right - x);
                if (width <= 0) continue;
                var ridge = new RectangleF(x, support.Top - height - 0.5f, width, height);
                int count = _field.GetVisiblePieces(ridge, pieces, support);
                for (int n = 0; n < count; n++)
                {
                    RectangleF part = pieces[n];
                    int left = Math.Clamp((int)Math.Floor(part.Left), 0, w);
                    int right = Math.Clamp((int)Math.Ceiling(part.Right), 0, w);
                    int top = Math.Clamp((int)Math.Floor(part.Top), 0, h);
                    int bottom = Math.Clamp((int)Math.Ceiling(part.Bottom), 0, h);
                    int a = (int)(255 * opacity * support.SnowOpacities[i]);
                    if (a <= 0) continue;
                    for (int y = top; y < bottom; y++)
                    {
                        double shade = (y + 0.5 - ridge.Top) / Math.Max(ridge.Height, 1);
                        uint red = (uint)(a * (1 - 0.11 * shade));
                        uint green = (uint)(a * (1 - 0.055 * shade));
                        uint white = ((uint)a << 24) | (red << 16) | (green << 8) | (uint)a;
                        for (int px = left; px < right; px++)
                            dst[(long)y * w + px] = white;
                    }
                    _lastRects.Add(new FlakeRect(left, top, right - left, bottom - top));
                }
            }
        }
        if (_field.SnowballVisible)
        {
            var ball = _field.Snowball;
            int left = Math.Max(0, (int)Math.Floor(ball.X - ball.Radius));
            int top = Math.Max(0, (int)Math.Floor(ball.Y - ball.Radius));
            int right = Math.Min(w, (int)Math.Ceiling(ball.X + ball.Radius));
            int bottom = Math.Min(h, (int)Math.Ceiling(ball.Y + ball.Radius));
            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                double dx = (x + 0.5 - ball.X) / ball.Radius;
                double dy = (y + 0.5 - ball.Y) / ball.Radius;
                double distance = dx * dx + dy * dy;
                if (distance > 1) continue;
                byte shade = (byte)Math.Clamp(245 - 38 * (dx * 0.4 + dy * 0.5 + 0.6), 185, 255);
                dst[(long)y * w + x] = 0xff000000u | ((uint)shade << 16) | ((uint)Math.Min(255, shade + 6) << 8) | 255u;
            }
            _lastRects.Add(new FlakeRect(left, top, right - left, bottom - top));
        }

        var ptDst = new POINT(_originX, _originY);
        // The source bitmap and destination window have identical physical dimensions.
        var sz = new SIZE(_width, _height);
        var ptSrc = new POINT(0, 0);
        var blend = new BLENDFUNCTION
        {
            BlendOp = AC_SRC_OVER,
            BlendFlags = 0,
            SourceConstantAlpha = 255,
            AlphaFormat = AC_SRC_ALPHA,
        };
        if (!UpdateLayeredWindow(_windowHandle, IntPtr.Zero, ref ptDst, ref sz, _memDc, ref ptSrc, 0, ref blend, ULW_ALPHA))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    /// <summary>把一块矩形擦成全透明。</summary>
    private static unsafe void ClearRect(uint* dst, int dw, int dh, FlakeRect r)
    {
        int x0 = Math.Max(0, r.X);
        int y0 = Math.Max(0, r.Y);
        int x1 = Math.Min(dw, r.X + r.Width);
        int y1 = Math.Min(dh, r.Y + r.Height);
        int len = x1 - x0;
        if (len <= 0) return;
        for (int y = y0; y < y1; y++)
            NativeMemory.Clear(dst + (long)y * dw + x0, (nuint)(len * 4));
    }

    /// <summary>
    /// Blend a white or ice-tinted alpha mask into the premultiplied surface.
    /// </summary>
    private static unsafe void BlendSprite(
        uint* dst, int dw, int dh, int x0, int y0, byte[] spr, int size, double alpha, RectangleF clip,
        Color? tint = null)
    {
        Color color = tint ?? Color.White;
        int sx0 = Math.Max(0, Math.Max(-x0, (int)Math.Ceiling(clip.Left) - x0));
        int sy0 = Math.Max(0, Math.Max(-y0, (int)Math.Ceiling(clip.Top) - y0));
        int sx1 = Math.Min(size, Math.Min(dw - x0, (int)Math.Ceiling(clip.Right) - x0));
        int sy1 = Math.Min(size, Math.Min(dh - y0, (int)Math.Ceiling(clip.Bottom) - y0));
        if (sx0 >= sx1 || sy0 >= sy1) return;
        for (int sy = sy0; sy < sy1; sy++)
        {
            int y = y0 + sy;
            uint* drow = dst + (long)y * dw;
            int srow = sy * size;
            for (int sx = sx0; sx < sx1; sx++)
            {
                int x = x0 + sx;
                int sa = spr[srow + sx];
                if (sa == 0) continue;
                int a = (int)(sa * alpha);
                if (a == 0) continue;

                uint na = (uint)(255 - a);
                uint ua = (uint)a;
                uint d = drow[x];
                uint db = ((d & 0xFF) * na) / 255 + ua * color.B / 255;
                uint dg = (((d >> 8) & 0xFF) * na) / 255 + ua * color.G / 255;
                uint dr = (((d >> 16) & 0xFF) * na) / 255 + ua * color.R / 255;
                uint da = (((d >> 24) & 0xFF) * na) / 255 + ua;
                drow[x] = (da << 24) | (dr << 16) | (dg << 8) | db;
            }
        }
    }

    /// <summary>
    /// 生成一个实心雪粒：核心完全不透明，只有最外一圈快速收边。
    /// 不要做成柔光绒球，那样看着轻飘。
    /// </summary>
    internal static int SpriteFamily(SnowStyle style, double seed, double shapeMixPercent = 35) => style switch
    {
        SnowStyle.Crystal => 1,
        SnowStyle.Mixed => ((int)(seed * 1000) & 7) switch { 0 or 1 => 1, 2 => 2, _ => 0 },
        SnowStyle.HandDrawn => HandDrawnFamily(seed, shapeMixPercent),
        SnowStyle.HandDrawnOnly => HandDrawnFamily(seed, 100),
        _ => 0,
    };

    private static int HandDrawnFamily(double seed, double shapeMixPercent)
    {
        double unit = seed / (2 * Math.PI);
        unit -= Math.Floor(unit);
        double mix = Math.Clamp(shapeMixPercent, 0, 100) / 100.0;
        return unit >= mix ? 0 : SnowflakeArtwork.FirstFamily
            + Math.Min(SnowflakeArtwork.Count - 1, (int)(unit / Math.Max(mix, 0.0001) * SnowflakeArtwork.Count));
    }

    internal static int HandDrawnSizeIndex(double radius, ReadOnlySpan<int> sizes)
    {
        // Sparse branches need a little more room than a filled grain. This is
        // visual only: mass, collisions and deposited snow quantity stay intact.
        double diameter = Math.Max(14, radius * 2 * 1.75);
        int best = 0;
        for (int i = 1; i < sizes.Length; i++)
            if (Math.Abs(sizes[i] - diameter) < Math.Abs(sizes[best] - diameter)) best = i;
        return best;
    }

    internal static byte[] MakeSprite(int size, int shape = 0)
    {
        if (shape >= SnowflakeArtwork.FirstFamily)
            return SnowflakeArtwork.MakeMask(size, shape - SnowflakeArtwork.FirstFamily);
        var alpha = new byte[size * size];
        double r = size * 0.5;
        double inv = 1.0 / r;
        double soft = size >= 18 ? 0.30 : size >= 12 ? 0.26 : 0.22;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double dx = x + 0.5 - r;
                double dy = y + 0.5 - r;
                double ax = Math.Abs(dx) * inv, ay = Math.Abs(dy) * inv;
                double d = shape switch
                {
                    1 => Math.Max(ay / 0.8660254, ax + ay / 1.7320508),
                    2 => ax + ay,
                    _ => Math.Sqrt(dx * dx + dy * dy) * inv,
                };
                if (d >= 1.0) continue;
                double edge = (1.0 - d) / soft;
                double a = edge >= 1.0 ? 1.0 : edge;
                alpha[y * size + x] = (byte)(a * 255.0);
            }
        }
        return alpha;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            SystemEvents.PowerModeChanged -= OnPowerChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            _renderRunning = false;
            bool stopped = _renderThread == null || _renderThread.Join(2000);
            if (!stopped)
            {
                Log.Info("Renderer is still stopping; native resources retained until process exit.");
                base.Dispose(disposing);
                return;
            }
            ReleaseSurface();
            _maintenanceTimer.Stop();
            _maintenanceTimer.Dispose();
            if (IsHandleCreated)
            {
                UnregisterHotKey(Handle, 1);
                UnregisterHotKey(Handle, 2);
            }
        }
        base.Dispose(disposing);
    }
}
