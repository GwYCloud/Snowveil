using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace ZenSnow;

/// <summary>A temporary window moves itself; it never moves the user's pointer or other apps.</summary>
internal sealed class PreviewChecks : ApplicationContext
{
    private readonly SnowField _field;
    private readonly OverlayWindow _overlay;
    private readonly PreviewWindow _sample;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly double _cpuStart;
    private int _moves;
    private bool _closed;
    private bool _sampleHidden;
    private readonly bool _keepOpen;
    private bool _reported;
    private bool _disposed;
    private readonly bool _motion;
    private bool _measuring;
    private double _nextBurst = 6.8;
    private Task<bool>? _seed;
    private FrameReport _motionReport;
    private bool _announcedMotion;
    private readonly List<Task<bool>> _burstChecks = new();
    private readonly bool _mouseWind;
    private Task<bool>? _mouseWindStarted;
    private Task<(int Upper, int Lower, int Falling, double MeanY)>? _mouseWindSample;

    public PreviewChecks(bool keepOpen, bool features = false, bool motion = false, bool mouseWind = false)
    {
        _mouseWind = mouseWind;
        _motion = motion;
        _keepOpen = keepOpen;
        _cpuStart = _process.TotalProcessorTime.TotalSeconds;
        var settings = SnowSettings.Load();
        settings.AutoHideFullscreen = false;
        settings.Fps = 60;
        if (features)
        {
            settings.Style = SnowStyle.Mixed;
            settings.SnowDepth = 24;
            settings.MouseInteraction = true;
            settings.ClickBurst = true;
        }
        if (motion)
        {
            settings.Density = 700;
            settings.MouseInteraction = settings.ClickBurst = false;
        }
        if (mouseWind)
        {
            settings.Style = SnowStyle.HandDrawn;
            settings.MouseInteraction = true;
            settings.ClickBurst = false;
            settings.Wind = 0;
        }
        _sample = new PreviewWindow();
        _sample.Show();
        Native.SetWindowPos(_sample.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
        _field = new SnowField(settings, IntPtr.Zero);
        if (motion) _field.UseProbeWindows(_sample.Handle);
        _overlay = new OverlayWindow(_field);
        _overlay.HotkeyPressed += id => { if (id == 2) Finish(); };
        _overlay.Start();
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    private void Tick()
    {
        double t = _clock.Elapsed.TotalSeconds;
        double moving = Math.Max(0, t - 6);
        if (_motion && t >= 7.2 && !_announcedMotion)
        {
            _announcedMotion = true;
            _sample.Text = "ZenSnow · 爆散与惯性预览";
        }
        if (_motion && t >= 2 && _seed == null)
        {
            IntPtr sampleHandle = _sample.Handle;
            _seed = _field.Probe(field => field.SeedProbeSnow(sampleHandle, 500));
        }
        if (_motion && t >= 6 && !_measuring)
        {
            _measuring = true;
            _overlay.StartFrameMeasurement();
        }
        if (_mouseWind && t >= 6 && _mouseWindStarted == null)
        {
            IntPtr handle = _sample.Handle;
            _mouseWindStarted = _field.Probe(field => field.BeginMouseWindProbe(handle));
            _sample.Text = "ZenSnow · 鼠标路径风验收";
        }
        // Observe during the brush: a whole second later the lifted grains can
        // already have landed again, which tests settling rather than the gust.
        if (_mouseWind && t >= 6.4 && _mouseWindSample == null)
        {
            IntPtr handle = _sample.Handle;
            _mouseWindSample = _field.Probe(field => field.InspectProbeSnow(handle, IntPtr.Zero, 500));
        }
        if (t >= 6 && t < 17)
        {
            int x = 520 + (int)((_motion ? 350 : 280) * Math.Sin(moving * (_motion ? 3.0 : 1.8)));
            int y = 105 + (int)(55 * Math.Sin(moving * 1.2));
            if (!_mouseWind)
                Native.SetWindowPos(_sample.Handle, IntPtr.Zero, x, y, 0, 0,
                    Native.SWP_NOACTIVATE | Native.SWP_NOSIZE | 0x0004);
            _moves++;
            if (_motion && !_mouseWind && t >= _nextBurst)
            {
                _nextBurst = t + 1.5;
                IntPtr sampleHandle = _sample.Handle;
                _burstChecks.Add(_field.Probe(field => field.BurstProbeSnow(sampleHandle)));
            }
        }
        if (t >= 17 && !_sampleHidden)
        {
            if (_motion) _motionReport = _overlay.ReadFrameMeasurement();
            _sampleHidden = true;
            _sample.Hide();
        }
        if (t >= 20 && !_reported)
        {
            _reported = true;
            _process.Refresh();
            double cpu = (_process.TotalProcessorTime.TotalSeconds - _cpuStart) / t * 100;
            Native.GetCursorPos(out var cursor);
            bool clickThrough = Native.WindowFromPoint(cursor) != _overlay.Handle;
            Log.Info($"PREVIEW CHECK: renderer={_overlay.RendererName} moves={_moves} " +
                $"cpuOneCore={cpu:F1}% memoryMiB={_process.WorkingSet64 / 1048576.0:F1} clickThrough={clickThrough}");
            if (_motion)
            {
                bool burstsPassed = _burstChecks.Count >= 5 && _burstChecks.All(task =>
                    task.IsCompletedSuccessfully && task.Result);
                if (_mouseWind)
                {
                    bool gesturePass = _mouseWindStarted?.IsCompletedSuccessfully == true
                        && _mouseWindSample?.IsCompletedSuccessfully == true;
                    if (gesturePass)
                    {
                        var state = _mouseWindSample!.Result;
                        gesturePass = state.Upper > 0 && state.Falling > 0
                            && state.Upper + state.Falling == 500;
                        Log.Info($"MOUSE WIND WINDOW {(gesturePass ? "PASS" : "FAIL")}: " +
                            $"resting={state.Upper} falling={state.Falling} total={state.Upper + state.Falling}/500; " +
                            "production pointer sampling with synthetic gesture; real pointer untouched");
                    }
                    burstsPassed = gesturePass;
                }
                Log.Info($"MOTION CHECK: density=700 seededBank=500 moves={_moves} " +
                    $"frames={_motionReport.Frames} fps={_motionReport.Fps:F1} " +
                    $"p95GapMs={_motionReport.P95GapMs:F2} p95WorkMs={_motionReport.P95WorkMs:F2} " +
                    $"maxGapMs={_motionReport.MaxGapMs:F2}; realWin32Window=true; pointerInput=false");
                if (_motionReport.Fps < 45 || _motionReport.P95GapMs > 40 || !burstsPassed)
                    Environment.ExitCode = 1;
                else if (_mouseWind) Log.Info("MOUSE WIND PASS: partial bank peeling, conserved grains and production GDI frame pacing");
                else Log.Info($"MOTION PASS: frame pacing and {_burstChecks.Count} conserving bursts on a moving real window");
            }
            if (!clickThrough || _moves < 100)
                Environment.ExitCode = 1;
            if (!_keepOpen) Finish();
            else _sample.Show();
        }
        _sample.Status = _mouseWind && t >= 6 && t < 17 ? "路径风测试：轻推、卷雪、风渐渐散去（不操作鼠标）"
            : t < 6 ? "等待雪花落到窗口上沿"
            : t < 17 ? "正在自动移动 · 鼠标不受影响"
            : t < 20 ? "窗口隐藏 · 积雪正在错峰下落"
            : "验证完成 · 可拖动窗口观察积雪   Ctrl+Alt+F10 退出";
        _sample.Invalidate();
    }

    private void Finish()
    {
        if (_closed) return;
        _closed = true;
        _timer.Stop();
        _overlay.Close();
        _sample.Close();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _timer.Dispose();
            _overlay.Dispose();
            _field.Dispose();
            _sample.Dispose();
            _process.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class PreviewWindow : Form
    {
        public string Status = "";
        protected override bool ShowWithoutActivation => true;

        public PreviewWindow()
        {
            Text = "ZenSnow · 效果验证";
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(520, 105, 1050, 540);
            BackColor = Color.FromArgb(17, 26, 39);
            ForeColor = Color.FromArgb(226, 239, 250);
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var titleFont = new Font("Microsoft YaHei UI", 34, FontStyle.Bold, GraphicsUnit.Pixel);
            using var bodyFont = new Font("Microsoft YaHei UI", 22, FontStyle.Regular, GraphicsUnit.Pixel);
            using var smallFont = new Font("Microsoft YaHei UI", 17, FontStyle.Regular, GraphicsUnit.Pixel);
            using var titleBrush = new SolidBrush(ForeColor);
            using var bodyBrush = new SolidBrush(Color.FromArgb(147, 176, 202));
            using var accent = new SolidBrush(Color.FromArgb(115, 211, 231));
            g.DrawString("ZenSnow", titleFont, titleBrush, 48, 62);
            g.DrawString("细雪落下，积在窗沿。", bodyFont, bodyBrush, 52, 128);
            g.DrawString("鼠标穿透   ·   紧密雪带   ·   窗口跟随", smallFont, bodyBrush, 52, 183);
            using var line = new Pen(Color.FromArgb(45, 67, 88));
            g.DrawLine(line, 52, 253, ClientSize.Width - 52, 253);
            g.DrawString(Status, smallFont, accent, 52, 288);
            g.DrawString("这个测试窗口会自行移动，不会操作其他窗口。", smallFont, bodyBrush, 52, 336);
        }
    }
}
