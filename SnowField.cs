using System.Runtime.InteropServices;
using System.Threading;
using static ZenSnow.Native;

namespace ZenSnow;

internal enum FlakeState : byte
{
    Falling,
    Settling,
    /// <summary>已经松开、正在倒计时，让同一片雪带上的雪错开掉，不要整片一起落。</summary>
    Detaching,
    Inactive,
}

/// <summary>一片雪。</summary>
internal struct Flake
{
    public double X, Y;
    public double Vx, Vy;
    public double Size;        // 视觉半径（像素）
    public double BaseAlpha;
    public double SwayPhase;
    public double SwayAmp;
    public double SwayFreq;
    public FlakeState State;
    public double SettleTime;
    public double SettleLife;
    public int SpriteIndex;

    /// <summary>停在哪条边上。窗口挪走或者这条边没了，雪就松开往下掉。</summary>
    public Surface? LandedOn;

    /// <summary>相对落脚窗口左上角的偏移。窗口每帧动，雪的绝对位置按这个重算。</summary>
    public double OffsetX;
    public double OffsetY;
    public bool LooseSnow;
    public double DetachDelay;
    public Surface? ReleasedFrom;
    public double ReleaseCooldown;
    public double GripStress, SlipVx;
    public double MouseStress;
    public double ImpulseX, ImpulseY, ImpulseTau;
    public double Rotation, Spin, FlightAge;
    public Surface? AirPlane;
    public double FlowVx;
    public Surface? LastDepositedOn;
    /// <summary>约半数新雪会穿过应用窗口，但在窗口顶沿留下一小份积雪。</summary>
    public bool PassThroughWindows;
}

internal enum SurfaceKind : byte
{
    Window = 0,
    Taskbar = 1,
    Icon = 2,
    ScreenBottom = 3,
    ShellControl = 4,
    StatusBar = 5,
}

/// <summary>
/// 雪花可以停靠的一条水平边，本质是「一条能动的线」。
/// 按窗口句柄复用同一个对象，这样才能看出这条线这一帧往哪挪了：
/// 保存完整窗口矩形，供顶边和侧边的连续碰撞检测使用。
/// </summary>
internal sealed class Surface
{
    /// <summary>稳定标识：窗口句柄（屏幕底边和图标用假句柄）。</summary>
    public IntPtr Handle;
    public IntPtr OwnerHandle;
    public IntPtr RenderOwner => OwnerHandle != IntPtr.Zero ? OwnerHandle : Handle;
    public Rectangle OwnerOffset, OwnerBounds;
    public bool Interior;
    public bool ConfinesSnow => Interior && Kind is not (SurfaceKind.Taskbar or SurfaceKind.ShellControl);
    public double EmissionCredit;
    public long ContactStamp;
    public float[] RawSnowHeights = Array.Empty<float>();
    public Surface? LeftNeighbour, RightNeighbour;
    public long[]? LabelMembers;
    public double DepositCredit = 1;

    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
    public SurfaceKind Kind;
    public SurfaceMotion Motion;

    /// <summary>这一轮采集里还在不在。</summary>
    public volatile bool Alive;

    /// <summary>诊断用：累计接过多少片雪。</summary>
    public int Hits;
    public const int SnowStep = 3;
    public float[] SnowHeights = Array.Empty<float>();
    public float[] SnowOpacities = Array.Empty<float>();
}

/// <summary>
/// 雪花场：生成、下落、撞到窗口顶边后停住、窗口移动时把雪顶起来 / 放掉，
/// 以及到时间融化。坐标一律相对虚拟屏幕左上角。
/// </summary>
internal sealed partial class SnowField : IDisposable
{
    private static readonly int[] SpriteDiameters = { 4, 6, 8, 10, 12, 14, 18, 22, 28, 36, 46, 58 };

    private readonly object _collectLock = new();
    private readonly Random _rng = new();
    private readonly Dictionary<IntPtr, Surface> _surfaceCache = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>UI 线程自己记的上一帧各条边的位置，用来看出窗口怎么动的。</summary>
    private readonly Dictionary<IntPtr, MotionSample> _seen = new();
    private readonly Dictionary<IntPtr, MotionSample> _obstacleSeen = new();
    private long _physicsFrame;
    private double _stepStart, _stepEnd = 1;
    private bool _collidersMoving;
    private bool _desktopRevealed;

    /// <summary>窗口一动就置位，采集器看到就立刻重采。</summary>
    private volatile bool _dirty = true;

    /// <summary>正在被拖动/移动的那个窗口。只重新量它一个，不跑全量枚举。</summary>
    private IntPtr _dirtyWindow;
    private double _lastCollectMs;
    private double _lastFullCollectMs;

    /// <summary>最近 250ms 内有没有窗口在动。拖动时渲染要让一让，别跟 DWM 抢带宽。</summary>
    public bool IsWindowMoving => _clock.Elapsed.TotalMilliseconds - _lastMoveMs < 250.0;
    private double _lastMoveMs = double.NegativeInfinity;

    private WinEventDelegate? _winEventProc;
    private IntPtr _winEventHookLoc;
    private IntPtr _winEventHookFg;
    private IntPtr _winEventHookLifecycle;

    private Flake[] _flakes = Array.Empty<Flake>();
    private int _emitterDensity;
    private double _emissionCredit;
    private double _retirementCredit;
    private bool _retireFixedSnow;
    private double _weatherFrom, _weatherTo, _weatherStart, _weatherDuration;
    private bool _appliedFreeDrift;
    private int _freeCursor;
    private volatile Surface[] _surfaces = Array.Empty<Surface>();
    private WindowObstacle[] _obstacles = Array.Empty<WindowObstacle>();
    private sealed class WindowObstacle
    {
        public IntPtr Handle;
        public RECT Bounds;
        public RECT PreviousBounds;
        public bool Tracked;
        public bool Visible;
        public bool IsTaskbar;
    }
    private volatile bool _rebuildRequested;

    private bool IsTaskbarObstacle(WindowObstacle obstacle)
    {
        if (obstacle.IsTaskbar) return true;
        foreach (var root in _shellRoots)
            if (root.Role == ShellRole.Taskbar && root.Handle == obstacle.Handle) return true;
        return false;
    }

    private volatile SnowSettings _settings;
    private IntPtr _ownHwnd;

    private double _time;
    private double _screenW;
    private double _screenH;
    private int _virtualX;
    private int _virtualY;
    private DesktopLayout _layout = new(new Rectangle(0, 0, 1, 1), Array.Empty<Rectangle>());

    private volatile bool _disposed;
    private int _findCalls;
    private int _findHits;
    private int _pushCount;
    private int _releaseCount;
    private int _ctSkipped;

    public SnowField(SnowSettings settings, IntPtr ownHwnd)
    {
        _settings = settings;
        _appliedFlakeSize = settings.FlakeSize;
        _appliedMeltSeconds = settings.MeltSeconds;
        _ownHwnd = ownHwnd;

        // 33ms 醒一次：平时 400ms 才真采一次，窗口一有动静就立刻采，
        // 这样拖动窗口时雪的响应是「下一帧」，不是「半秒后」。
        // Window collection and physics share the render thread. WinEvent callbacks
        // only record notifications, so no half-updated surfaces escape to a frame.

        _winEventProc = OnWinEvent;
        _winEventHookLoc = SetWinEventHook(
            EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero, _winEventProc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _winEventHookFg = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _winEventProc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _winEventHookLifecycle = SetWinEventHook(
            0x8000, 0x8004, IntPtr.Zero, _winEventProc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    private void OnWinEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // idObject 0 = 整个窗口；子元素（光标、滚动条）不用管
        if (idObject != 0) return;

        // 位置变化只重新量那一个窗口——拖动时它每秒会触发几十次，
        // 每次都跑 EnumWindows 枚举全部窗口的话，拖动会明显发涩。
        if (evt == EVENT_OBJECT_LOCATIONCHANGE && hwnd != IntPtr.Zero)
        {
            Interlocked.Exchange(ref _dirtyWindow, hwnd);
            _lastMoveMs = _clock.Elapsed.TotalMilliseconds;
            return;
        }

        _dirty = true;
    }

    private void PumpCollect()
    {
        if (_disposed) return;

        double now = _clock.Elapsed.TotalMilliseconds;

        // 全量刷新：显示/隐藏、前台切换，或者离上次全量超过 400ms
        bool needFull = _dirty || now - _lastFullCollectMs >= 400.0;

        if (!needFull)
        {
            IntPtr dw = Interlocked.Exchange(ref _dirtyWindow, IntPtr.Zero);
            if (dw != IntPtr.Zero)
            {
                SafeUpdateOneSurface(dw);
                _lastCollectMs = now;
            }
            return;
        }

        Interlocked.Exchange(ref _dirtyWindow, IntPtr.Zero);
        _dirty = false;
        _lastCollectMs = now;
        _lastFullCollectMs = now;
        SafeCollectSurfaces();
    }

    /// <summary>只重新量一个窗口的矩形，开销约等于一次 GetWindowRect。</summary>
    private void SafeUpdateOneSurface(IntPtr h)
    {
        try
        {
            lock (_collectLock)
            {
                if (_disposed) return;
                if (!_surfaceCache.TryGetValue(h, out var s)) return;
                if (!IsWindowVisible(h) || IsIconic(h)
                    || (IsCloaked(h) && s.Kind is not (SurfaceKind.Taskbar
                        or SurfaceKind.ShellControl or SurfaceKind.StatusBar))) return;
                if (!TryGetBounds(h, out var r)) return;

                s.Left = r.Left - _virtualX;
                s.Top = r.Top - _virtualY;
                s.Right = r.Right - _virtualX;
                s.Bottom = r.Bottom - _virtualY;
                s.Alive = true;
            }
        }
        catch
        {
            // 单个窗口量失败就等下一次全量
        }
    }

    public SnowSettings Settings
    {
        get => _settings;
        set
        {
            if (value.Density < _settings.Density || (_settings.VariableSnowfall && !value.VariableSnowfall))
                _retireFixedSnow = true;
            _settings = value;
            _rebuildRequested = true;
            _dirty = true;
        }
    }

    public ReadOnlySpan<Flake> Flakes => _flakes;
    public ReadOnlySpan<Surface> Surfaces => _surfaces;

    public static ReadOnlySpan<int> SpriteSizes => SpriteDiameters;

    public void SetOwnHwnd(IntPtr hwnd) => _ownHwnd = hwnd;

    /// <summary>屏幕尺寸变化时重建。坐标为虚拟屏幕宽高。</summary>
    public void SetBounds(int width, int height, int virtualX, int virtualY, Rectangle[]? displays = null)
    {
        lock (_collectLock)
        {
            _screenW = width;
            _screenH = height;
            _virtualX = virtualX;
            _virtualY = virtualY;
            _layout = new DesktopLayout(new Rectangle(virtualX, virtualY, width, height),
                displays ?? new[] { new Rectangle(virtualX, virtualY, width, height) });
            _surfaceCache.Clear();
            _seen.Clear();
            _obstacleSeen.Clear();
            _surfaces = Array.Empty<Surface>();
            _obstacles = Array.Empty<WindowObstacle>();
            _shellGeneration++;
            _lastShellRequest = double.NegativeInfinity;
            _appliedShellSnapshot = null;
            _appliedDesktopSnapshot = null;
            _desktopBanks = Array.Empty<ShellEdge>();
            _dirty = true;
            ResetMouseWind();
            RebuildFlakes();
        }
    }

    private void RebuildFlakes()
    {
        _appliedFlakeSize = _settings.FlakeSize;
        int target = Math.Clamp(_settings.Density, 20, 1600);
        _emitterDensity = Math.Max(target, _settings.VariableSnowfall ? _settings.SnowfallMaximum : 0);
        var flakes = new Flake[ParticleCapacity(_emitterDensity, _settings.MeltSeconds)];
        for (int i = 0; i < flakes.Length; i++)
        {
            flakes[i].State = FlakeState.Inactive;
            if (i < target) Respawn(ref flakes[i], scattered: true);
        }
        _flakes = flakes;
        _emissionCredit = 0;
        _freeCursor = target;
        _seen.Clear();
    }

    /// <summary>每帧调用。dt 单位秒。</summary>
    public void Update(double dt)
    {
        if (dt <= 0) return;
        double motionDt = dt;
        if (dt > 0.1) dt = 0.1;
        ApplyParticleSettings();
        if (_appliedFreeDrift != _settings.FreeDriftMode)
        {
            if (_settings.FreeDriftMode) { BurstSnowball(); ReleaseSettledForFreeDrift(); }
            _appliedFreeDrift = _settings.FreeDriftMode;
        }
        if (_rebuildRequested)
        {
            _rebuildRequested = false;
            _emitterDensity = Math.Max(_settings.Density, _settings.VariableSnowfall ? _settings.SnowfallMaximum : 0);
            GrowParticlePool();
        }
        if (!ReferenceEquals(_appliedShellSnapshot, _shellScanner.Snapshot)) _dirty = true;
        if (!ReferenceEquals(_appliedDesktopSnapshot, _desktopScanner.Snapshot)) _dirty = true;
        PumpCollect();

        UpdateDesktopRevealState();

        // 窗口可能正被拖着，每帧量一次实时位置，雪才能连着窗口平滑移动
        RefreshSurfaceBounds();

        // 再看窗口这一帧怎么动的：上移顶雪
        SyncSurfaces(motionDt);
        PumpPhysicsProbes();
        PollMouse(motionDt);

        AdvanceFlakes(dt);
    }

    private void UpdateDesktopRevealState()
    {
        SetDesktopRevealed(IsDesktopRevealedNow());
    }

    private bool IsDesktopRevealedNow()
    {
        bool visibleApplication = false;
        EnumWindows((h, _) =>
        {
            if (h == _ownHwnd || !IsWindowVisible(h) || IsIconic(h))
                return true;
            string cls = GetClassName(h);
            bool shell = cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
            if (cls is "Progman" or "WorkerW" || shell || IsClickThrough(h) || IsDecorativeOverlay(h))
                return true;
            if (IsCloaked(h)) return true;
            visibleApplication = true;
            return false;
        }, IntPtr.Zero);
        // Win+D can leave Progman as the foreground owner, but a visible
        // non-activating window may still be on screen (including our probes).
        // Presence of any normal app scene wins over that foreground hint.
        return !visibleApplication;
    }

    private void SetDesktopRevealed(bool revealed)
    {
        if (revealed == _desktopRevealed) return;
        _desktopRevealed = revealed;
        _dirty = true;
        if (!revealed) return;

        // Win+D can leave application HWNDs technically visible while DWM
        // places the desktop above them. Release their banks immediately so a
        // hidden window cannot leave a floating, frozen ridge on the desktop.
        foreach (var support in _surfaces)
        {
            if (support.Kind != SurfaceKind.Window) continue;
            support.Alive = false;
            foreach (ref var flake in _flakes.AsSpan())
            {
                if (flake.State != FlakeState.Settling || !ReferenceEquals(flake.LandedOn, support))
                    continue;
                flake.X = support.Left + flake.OffsetX;
                flake.Y = support.Top + flake.OffsetY - 1;
                flake.State = FlakeState.Falling;
                flake.LandedOn = null;
                flake.AirPlane = null;
                flake.ReleasedFrom = null;
                flake.ReleaseCooldown = 0;
                flake.LooseSnow = true;
                flake.FlightAge = 0;
                flake.Vy = Math.Max(28, flake.Vy);
                flake.GripStress = flake.SlipVx = flake.FlowVx = 0;
            }
        }
    }

    private void AdvanceFlakes(double dt)
    {
        double w = _screenW, h = _screenH;
        var flakes = _flakes;
        _desktopDeposits.Clear();
        foreach (var s in _surfaces)
            if (s.Alive && s.Kind is SurfaceKind.Icon or SurfaceKind.Taskbar or SurfaceKind.ShellControl)
                s.DepositCredit = Math.Min(2, s.DepositCredit
                    + dt * Math.Clamp((s.Right - s.Left) / 100.0, 0.5, 2));
        // Integrate short steps and sweep the windows over the matching interval.
        int steps = Math.Clamp((int)Math.Ceiling(dt * 120), 1, 12);
        double subDt = dt / steps;
        for (int step = 0; step < steps; step++)
        {
            _stepStart = step / (double)steps;
            _stepEnd = (step + 1) / (double)steps;
            _time += subDt;
            PrepareMouseWind();
            AdvanceSnowball(subDt);
            for (int i = 0; i < flakes.Length; i++)
            {
                ref var f = ref flakes[i];
                if (f.State == FlakeState.Falling)
                    UpdateFalling(ref f, subDt, w, h);
                else if (f.State == FlakeState.Settling)
                    UpdateSettling(ref f, subDt);
                else if (f.State == FlakeState.Detaching)
                    UpdateDetaching(ref f, subDt);
            }
        }
        _stepStart = 0;
        _stepEnd = 1;
        EmitFreshSnow(dt);
        if (!_settings.FreeDriftMode) { EmitInteriorSnow(dt); EmitDesktopDeposits(); }
        BuildSnowRidges();
        PublishSnowballTargets();
    }

    private static int ParticleCapacity(int density, double meltSeconds) =>
        Math.Clamp(density * ((int)Math.Ceiling(meltSeconds / 8) + 4), density * 4, 64000);

    private void GrowParticlePool()
    {
        int capacity = ParticleCapacity(_emitterDensity, _settings.MeltSeconds);
        if (capacity <= _flakes.Length) return;
        int previous = _flakes.Length;
        Array.Resize(ref _flakes, capacity);
        for (int i = previous; i < capacity; i++) _flakes[i].State = FlakeState.Inactive;
    }

    private void EmitFreshSnow(double dt)
    {
        int airborne = 0;
        foreach (ref readonly var f in _flakes.AsSpan())
            if (f.State is FlakeState.Falling or FlakeState.Detaching) airborne++;
        int target = WeatherDensity();
        _emissionCredit = Math.Min(8, _emissionCredit + target / 8.0 * dt);
        // Let changing weather thin the existing stream gradually.
        if ((_settings.VariableSnowfall || _retireFixedSnow) && airborne > target)
        {
            _retirementCredit = Math.Min(8, _retirementCredit + (airborne - target) * dt * 0.3);
            int retire = (int)_retirementCredit;
            foreach (ref var flake in _flakes.AsSpan())
                if (retire > 0 && flake.State == FlakeState.Falling && !flake.LooseSnow)
                { flake.State = FlakeState.Inactive; retire--; _retirementCredit--; }
        }
        else { _retirementCredit = 0; _retireFixedSnow = false; }
        int needed = Math.Min(Math.Max(0, target - airborne), (int)_emissionCredit);
        for (int i = 0, emitted = 0; i < _flakes.Length && emitted < needed; i++)
        {
            int index = _freeCursor++ % _flakes.Length;
            if (_flakes[index].State != FlakeState.Inactive) continue;
            Respawn(ref _flakes[index], scattered: false);
            emitted++;
            _emissionCredit--;
        }
        _freeCursor %= Math.Max(1, _flakes.Length);
    }

    private void BuildSnowRidges()
    {
        foreach (var support in _surfaces)
        {
            int count = Math.Clamp((support.Right - support.Left) / Surface.SnowStep + 2, 2, 16000);
            if (support.SnowHeights.Length != count)
            {
                support.SnowHeights = new float[count];
                support.SnowOpacities = new float[count];
                support.RawSnowHeights = new float[count];
            }
            else
            {
                Array.Clear(support.SnowHeights);
                Array.Clear(support.SnowOpacities);
            }
        }
        foreach (ref readonly var flake in _flakes.AsSpan())
        {
            if (flake.State != FlakeState.Settling || flake.LandedOn is not { Alive: true } s) continue;
            float life = (float)Math.Clamp(2.0 - 2.0 * flake.SettleTime / Math.Max(flake.SettleLife, 0.001), 0, 1);
            int center = (int)(flake.OffsetX / Surface.SnowStep);
            // Each grain spreads a little on landing, producing a dense thin ridge.
            const int spread = 6;
            for (int cell = Math.Max(0, center - spread); cell <= Math.Min(s.SnowHeights.Length - 1, center + spread); cell++)
            {
                float kernel = 1f - Math.Abs(cell - center) / (float)(spread + 1);
                s.SnowHeights[cell] += kernel * (float)_settings.DepositRate * life;
                s.SnowOpacities[cell] = Math.Max(s.SnowOpacities[cell], life * Math.Min(1, kernel * 2));
            }
        }
        foreach (var s in _surfaces)
        {
            if (s.RawSnowHeights.Length != s.SnowHeights.Length)
                s.RawSnowHeights = new float[s.SnowHeights.Length];
            Array.Copy(s.SnowHeights, s.RawSnowHeights, s.SnowHeights.Length);
            FindBankNeighbours(s);
            for (int i = 0; i < s.SnowHeights.Length; i++)
            {
                double x = s.Left + i * Surface.SnowStep;
                if (!s.Alive || x >= s.Right || !IsExposed(s, x))
                {
                    s.SnowHeights[i] = 0;
                    s.SnowOpacities[i] = 0;
                }
                else
                {
                    double maxDepth = BankCapacity(s, x - s.Left);
                    s.SnowHeights[i] = (float)Math.Min(maxDepth, s.SnowHeights[i]);
                }
            }
            RelaxBankProfile(s);
        }
    }

    /// <summary>Subtract window interiors from a sprite, including partial overlaps.</summary>
    public int GetVisiblePieces(RectangleF bounds, Span<RectangleF> pieces, Surface? support = null)
    {
        if (support is { ConfinesSnow: true })
            bounds = RectangleF.Intersect(bounds, support.OwnerBounds);
        if (bounds.Width <= 0 || bounds.Height <= 0) return 0;
        pieces[0] = bounds;
        int count = 1;
        foreach (var obstacle in _obstacles)
        {
            if (support != null && obstacle.Handle == support.RenderOwner) break;
            // Taskbar decoration receives deposits while airborne snow remains
            // visible across the complete taskbar bounds.
            if (IsTaskbarObstacle(obstacle)) continue;
            if (!obstacle.Visible) continue;
            var r = obstacle.Bounds;
            var cut = RectangleF.FromLTRB(r.Left - _virtualX, r.Top - _virtualY,
                r.Right - _virtualX, r.Bottom - _virtualY);
            int oldCount = count;
            for (int i = oldCount - 1; i >= 0; i--)
            {
                RectangleF part = pieces[i];
                RectangleF overlap = RectangleF.Intersect(part, cut);
                if (overlap.Width <= 0 || overlap.Height <= 0) continue;
                pieces[i] = pieces[--count];
                // Fail closed if a pathological desktop fragments beyond the fixed buffer.
                if (count + 4 > pieces.Length) continue;
                if (overlap.Top > part.Top)
                    pieces[count++] = RectangleF.FromLTRB(part.Left, part.Top, part.Right, overlap.Top);
                if (overlap.Bottom < part.Bottom)
                    pieces[count++] = RectangleF.FromLTRB(part.Left, overlap.Bottom, part.Right, part.Bottom);
                if (overlap.Left > part.Left)
                    pieces[count++] = RectangleF.FromLTRB(part.Left, overlap.Top, overlap.Left, overlap.Bottom);
                if (overlap.Right < part.Right)
                    pieces[count++] = RectangleF.FromLTRB(overlap.Right, overlap.Top, part.Right, overlap.Bottom);
            }
            if (count == 0) break;
        }
        return count;
    }

    // ───────────────────────── 窗口移动：顶雪 / 放雪 ─────────────────────────

    /// <summary>
    /// 每帧把各条边的实时位置量一遍（窗口拖动时尤其需要），
    /// 这样停在上面、按 Offset 重算位置的雪才是连续跟手的。
    /// </summary>
    public void RefreshSurfaceBounds()
    {
        foreach (var obstacle in _obstacles)
        {
            var hwnd = obstacle.Handle;
            // IsTaskbar is recorded during collection. Reusing it avoids a
            // GetClassName call for every obstacle on every render frame.
            bool shell = obstacle.IsTaskbar;
            obstacle.Visible = IsWindowVisible(hwnd) && !IsIconic(hwnd)
                && (!IsClickThrough(hwnd) || shell) && !IsCloaked(hwnd)
                && (!_desktopRevealed || shell);
            if (obstacle.Visible && TryGetBounds(hwnd, out var bounds))
            {
                obstacle.Bounds = bounds;
            }
            else
                obstacle.Visible = false;
        }
        var surfaces = _surfaces;
        for (int i = 0; i < surfaces.Length; i++)
        {
            var s = surfaces[i];
            if (s.Kind is SurfaceKind.ScreenBottom or SurfaceKind.Icon) continue;
            WindowObstacle? obstacle = null;
            IntPtr owner = s.RenderOwner;
            foreach (var candidate in _obstacles)
            {
                if (candidate.Handle != owner) continue;
                obstacle = candidate;
                break;
            }
            if (obstacle == null || !obstacle.Visible) { s.Alive = false; continue; }
            var r = obstacle.Bounds;
            if (s.OwnerHandle != IntPtr.Zero)
            {
                RefreshOwnedSurface(s, r);
                continue;
            }
            s.Left = r.Left - _virtualX;
            s.Top = r.Top - _virtualY;
            s.Right = r.Right - _virtualX;
            s.Bottom = r.Bottom - _virtualY;
            s.Alive = true;
        }
    }

    /// <summary>Only windows above this support in Z order can cover its top edge.</summary>
    private bool IsExposed(Surface support, double x)
    {
        double px = x + _virtualX;
        double py = support.Top + _virtualY;
        foreach (var obstacle in _obstacles)
        {
            if (obstacle.Handle == support.RenderOwner) break;
            if (!obstacle.Visible) continue;
            var r = obstacle.Bounds;
            if (px >= r.Left && px < r.Right && py >= r.Top && py < r.Bottom)
                return false;
        }
        return true;
    }

    public bool IsFlakeVisible(in Flake flake)
    {
        if (flake.State == FlakeState.Settling && flake.LandedOn is { } support)
            return support.Alive && IsExposed(support, flake.X);
        double px = flake.X + _virtualX;
        double py = flake.Y + _virtualY;
        var plane = SnowPlane(in flake);
        if (plane is { ConfinesSnow: true } && !plane.OwnerBounds.Contains((int)flake.X, (int)flake.Y))
            return false;
        foreach (var obstacle in _obstacles)
        {
            if (plane != null && obstacle.Handle == plane.RenderOwner)
                break;
            if (IsTaskbarObstacle(obstacle)) continue;
            if (!obstacle.Visible) continue;
            var r = obstacle.Bounds;
            if (px >= r.Left && px < r.Right && py >= r.Top && py < r.Bottom)
                return false;
        }
        return true;
    }

    // ───────────────────────────── 下落与停留 ─────────────────────────────

    /// <summary>
    /// 在 [y0, y1] 这段下落区间里，找横向覆盖 x 的最高一条表面。
    /// </summary>
    private Surface? FindSurface(double x0, double x1, double y0, double y1)
    {
        var flake = new Flake();
        return FirstContact(in flake, x0, y0, x1, y1, null, 0, topsOnly: true)?.Surface;
    }

    private void UpdateFalling(ref Flake f, double dt, double w, double h, bool age = true)
    {
        if (f.AirPlane is { } plane && (!plane.Alive
            || f.Y > plane.OwnerBounds.Bottom + 8 || f.X < plane.OwnerBounds.Left - 8
            || f.X > plane.OwnerBounds.Right + 8))
        {
            f.State = FlakeState.Inactive;
            f.AirPlane = f.LandedOn = f.ReleasedFrom = null;
            return;
        }
        if (age && f.LooseSnow && !_settings.FreeDriftMode && !AgeSnow(ref f, dt)) return;
        if (_settings.FreeDriftMode)
        {
            // Free drift is an atmospheric mode: no grain is allowed to become
            // a settled bank, including grains released by a previous mode.
            f.LooseSnow = false;
            f.LandedOn = null;
            f.AirPlane = null;
            UpdateFreeDrift(ref f, dt, w, h, age: false);
            return;
        }
        f.FlightAge += dt;
        f.ReleaseCooldown = Math.Max(0, f.ReleaseCooldown - dt);
        AdvanceImpulse(ref f, dt);
        var wind = WindVelocity(f.SwayPhase);
        var mouseWind = MouseWindAt(in f);
        double sway = Math.Sin(_time * f.SwayFreq + f.SwayPhase)
            * (1.2 + 4 * SmoothNoise(f.SwayPhase)) * _settings.Wind;
        double mass = Math.Clamp(f.Size / 3.0, 0.55, 1.8);
        double horizontalDrag = f.LooseSnow ? 0.65 + 0.75 / mass : 2.2;
        double gravity = f.LooseSnow ? 330 + 65 * mass : 42;
        double maxVy = (f.LooseSnow ? 280 + 65 * mass : 118) * _settings.Speed;
        double flutter = f.LooseSnow ? Math.Sin(_time * 3.1 + f.SwayPhase) * 7 : 0;
        double verticalDrag = gravity / maxVy;
        // A local moving air mass couples to BOTH axes with the same response.
        // Added drag bounds gust speed; normal gravity resumes as the wake fades.
        double mouseSpeed = Math.Sqrt(mouseWind.X * mouseWind.X + mouseWind.Y * mouseWind.Y);
        double mouseDrag = 4 * Math.Clamp(mouseSpeed / 150, 0, 1);
        double nx = f.X + DampedAxis(ref f.Vx,
            (wind.X + sway) * horizontalDrag + mouseWind.X * mouseDrag * 3 + flutter,
            horizontalDrag + mouseDrag, dt);
        double ny = f.Y + DampedAxis(ref f.Vy,
            gravity + wind.Y * verticalDrag + mouseWind.Y * mouseDrag * 3,
            verticalDrag + mouseDrag, dt);
        AdvanceRotation(ref f, dt);

        ResolveMotion(ref f, nx, ny, dt, null);
        if (f.State == FlakeState.Settling) return;
        if (f.LooseSnow && (f.X < -40 || f.X > w + 40 || f.Y > h + 40))
        {
            f.State = FlakeState.Inactive;
            f.AirPlane = f.LandedOn = f.ReleasedFrom = null;
            return;
        }

        if ((f.X < -48 && f.Vx < 0) || (f.X > w + 48 && f.Vx > 0)
            || (f.Y < -120 && f.Vy < 0) || (f.Y > h + 40 && f.Vy > 0))
            Respawn(ref f, scattered: false);
    }

    private void UpdateFreeDrift(ref Flake f, double dt, double w, double h, bool age = true)
    {
        if (f.AirPlane is { } plane && (!plane.Alive
            || f.Y > plane.OwnerBounds.Bottom + 8 || f.X < plane.OwnerBounds.Left - 8
            || f.X > plane.OwnerBounds.Right + 8))
        {
            f.State = FlakeState.Inactive;
            f.AirPlane = f.LandedOn = f.ReleasedFrom = null;
            return;
        }
        if (age && f.LooseSnow && !AgeSnow(ref f, dt)) return;
        f.FlightAge += dt;
        f.ReleaseCooldown = Math.Max(0, f.ReleaseCooldown - dt);
        AdvanceImpulse(ref f, dt);

        var wind = WindVelocity(f.SwayPhase);
        var mouseWind = MouseWindAt(in f);
        double randomness = Math.Clamp(_settings.FallRandomness, 0, 1);
        double phase = _time * (0.42 + randomness * 0.55) + f.SwayPhase;
        double swirlX = Math.Sin(phase * 1.17 + f.SwayPhase * 0.7) * (34 + 78 * randomness);
        double swirlY = Math.Cos(phase * 0.91 + f.SwayPhase * 1.3) * (30 + 72 * randomness);
        // A free-drift field must not settle into one fixed equilibrium point.
        // Slowly rotate the global flow and vary its magnitude; the two
        // incommensurate periods keep the movement continuous but non-repeating.
        double baseAngle = _settings.WindDirection * Math.PI / 180.0;
        double turn = _time * 0.22 + Math.Sin(_time * 0.19 + f.SwayPhase * 0.17) * (0.55 + randomness * 0.7)
            + Math.Sin(_time * 0.071 + f.SwayPhase * 0.43) * (0.24 + randomness * 0.36);
        double angle = baseAngle + turn;
        double gust = 1.0 + 0.28 * Math.Sin(_time * 0.31 + f.SwayPhase * 0.51)
            + 0.12 * Math.Sin(_time * 0.097 + f.SwayPhase * 1.7);
        double freeForce = (46 + 112 * Math.Clamp(_settings.Wind, 0, 4)) * Math.Max(0.72, gust);
        double freeWindX = Math.Cos(angle) * freeForce;
        double freeWindY = Math.Sin(angle) * freeForce;
        // A small phase-dependent transverse component stops all flakes from
        // tracing the same orbit while preserving a coherent global breeze.
        double tangent = Math.Sin(_time * 0.13 + f.SwayPhase * 0.9) * (14 + 28 * randomness);
        freeWindX += -Math.Sin(angle) * tangent;
        freeWindY += Math.Cos(angle) * tangent;
        double mouseSpeed = Math.Sqrt(mouseWind.X * mouseWind.X + mouseWind.Y * mouseWind.Y);
        double mouseDrag = 3.5 * Math.Clamp(mouseSpeed / 150, 0, 1);
        double drag = 1.22 + 0.7 * Math.Clamp(f.Size / 8, 0, 1);
        double targetX = freeWindX + swirlX + mouseWind.X * mouseDrag * 3.4;
        double targetY = freeWindY + swirlY + mouseWind.Y * mouseDrag * 3.4;
        double nx = f.X + DampedAxis(ref f.Vx, targetX * drag, drag + mouseDrag, dt);
        double ny = f.Y + DampedAxis(ref f.Vy, targetY * drag, drag + mouseDrag, dt);
        AdvanceRotation(ref f, dt);

        ResolveFreeDriftMotion(ref f, nx, ny, dt);
        BounceFreeEdge(ref f, w, h);
    }

    private static void BounceFreeEdge(ref Flake f, double w, double h)
    {
        double padding = Math.Max(1, f.Size);
        if (f.X < padding)
        {
            f.X = padding;
            if (f.Vx < 0) f.Vx = -f.Vx * 0.86;
        }
        else if (f.X > w - padding)
        {
            f.X = w - padding;
            if (f.Vx > 0) f.Vx = -f.Vx * 0.86;
        }
        if (f.Y < padding)
        {
            f.Y = padding;
            if (f.Vy < 0) f.Vy = Math.Max(52, -f.Vy * 0.94);
        }
        else if (f.Y > h - padding)
        {
            f.Y = h - padding;
            if (f.Vy > 0) f.Vy = -Math.Max(52, f.Vy * 0.94);
        }
    }

    private void UpdateSettling(ref Flake f, double dt)
    {
        if (!AgeSnow(ref f, dt)) return;
        var s = f.LandedOn;
        if (s == null || !s.Alive)
        {
            Detach(ref f, 1.8);
            return;
        }
        if (AdvanceMouseBankWind(ref f, s, dt)) return;
        if (AdvanceAvalanche(ref f, s, dt)) return;
        bool outside = f.OffsetX < 0 || f.OffsetX >= RightAt(s, _stepEnd) - LeftAt(s, _stepEnd);
        if (outside || LosesGrip(ref f, s, dt))
        {
            ReleaseForMotion(ref f, s, fling: !outside);
            UpdateFalling(ref f, dt, _screenW, _screenH, age: false);
            return;
        }

        // A small shear develops before release; normal slow dragging keeps an
        // exact offset and an intact bank.
        double shearTarget = 0;
        if (f.GripStress > 0.08)
            shearTarget = -s.Motion.SmoothVx * Math.Min(0.16, f.GripStress * 0.12);
        f.SlipVx = Lerp(f.SlipVx, shearTarget, 1 - Math.Exp(-dt / 0.075));
        f.OffsetX += f.SlipVx * dt;
        double x = LeftAt(s, _stepEnd) + f.OffsetX;
        f.OffsetY = -SnowContactDepth(s, f.OffsetX);
        double y = TopAt(s, _stepEnd) + f.OffsetY;
        if (!_collidersMoving)
        {
            f.X = x; f.Y = y;
            CarryMomentum(ref f, s, dt);
        }
        else ResolveMotion(ref f, x, y, dt, s);
    }

    private void UpdateDetaching(ref Flake f, double dt)
    {
        if (!AgeSnow(ref f, dt)) return;
        f.DetachDelay -= dt;
        if (f.DetachDelay > 0) return;
        f.State = FlakeState.Falling;
    }

    /// <summary>松开一片雪：先脱离支撑，随机等 maxDelay 秒再往下掉。</summary>
    private void Detach(ref Flake f, double maxDelay)
    {
        var previous = f.LandedOn;
        f.State = FlakeState.Detaching;
        f.LandedOn = null;
        f.AirPlane = null;
        f.LooseSnow = true;
        f.DetachDelay = _rng.NextDouble() * maxDelay;
        f.ReleasedFrom = previous;
        f.ReleaseCooldown = 0.25;
        f.Vy = Math.Max(20, f.Vy);
    }

    private void Respawn(ref Flake f, bool scattered)
    {
        var s = _settings;
        f.State = FlakeState.Falling;
        var display = _layout.SpawnDisplay(_rng.NextDouble());
        f.X = display.Left + _rng.NextDouble() * display.Width;
        // 初始铺雪只铺屏幕最上面一小条，让雪从一开始就落到各窗口的顶边上
        f.Y = scattered
            ? display.Top + _rng.NextDouble() * Math.Min(display.Height * 0.5, 220.0)
            : display.Top - _rng.NextDouble() * 90 - 16;
        f.Vx = 0;
        f.Vy = 45 + _rng.NextDouble() * 45;
        f.Size = (1.8 + _rng.NextDouble() * 3.6) * s.FlakeSize;
        f.BaseAlpha = 0.72 + _rng.NextDouble() * 0.24;
        f.SwayPhase = _rng.NextDouble() * Math.PI * 2;
        f.SwayFreq = 1.1 + _rng.NextDouble() * 1.6;
        f.SwayAmp = (1.2 + _rng.NextDouble() * 4.0) * s.Wind;
        f.SettleTime = 0;
        f.SettleLife = 0;
        f.SpriteIndex = PickSpriteIndex(f.Size);
        f.LandedOn = null;
        f.AirPlane = null;
        f.LooseSnow = false;
        f.DetachDelay = 0;
        f.ReleasedFrom = null;
        f.ReleaseCooldown = 0;
        f.GripStress = f.SlipVx = 0;
        f.MouseStress = 0;
        f.ImpulseX = f.ImpulseY = 0;
        f.ImpulseTau = 0.03;
        f.Rotation = f.SwayPhase;
        f.Spin = 0;
        f.FlightAge = 0;
        f.FlowVx = 0;
        f.LastDepositedOn = null;
        // Stable per-flake split: this is decided at spawn time, so a grain
        // never changes collision personality while it is falling.
        f.PassThroughWindows = SmoothNoise(f.SwayPhase * 7.31 + 19.7) >= 0.5;
        if (s.FreeDriftMode)
            SpawnFreeDrift(ref f, display);
        else
            SpawnInWind(ref f, display, scattered);
    }

    private void ReleaseSettledForFreeDrift()
    {
        foreach (ref var f in _flakes.AsSpan())
        {
            if (f.State == FlakeState.Inactive) continue;
            if (f.State == FlakeState.Settling || f.State == FlakeState.Detaching)
            {
                f.State = FlakeState.Falling;
                f.LooseSnow = false;
                f.LandedOn = null;
                f.AirPlane = null;
                f.ReleasedFrom = null;
                f.ReleaseCooldown = 0;
                f.SettleTime = f.SettleLife = 0;
                f.Vy = Math.Min(-24, f.Vy);
                f.Spin += (SmoothNoise(f.SwayPhase * 11.0) - 0.5) * 4;
            }
        }
    }

    private void SpawnFreeDrift(ref Flake f, Rectangle display)
    {
        int mask = _settings.FreeDriftSides & 15;
        if (mask == 0) mask = 15;
        int selected = _rng.Next(CountBits(mask));
        for (int bit = 1; bit <= 8; bit <<= 1)
        {
            if ((mask & bit) == 0) continue;
            if (selected-- != 0) continue;
            switch (bit)
            {
                case 1:
                    f.X = display.Left - f.Size - 4;
                    f.Y = display.Top + _rng.NextDouble() * display.Height;
                    f.Vx = 55 + _rng.NextDouble() * 90; f.Vy = (_rng.NextDouble() - 0.5) * 90;
                    break;
                case 2:
                    f.X = display.Left + _rng.NextDouble() * display.Width;
                    f.Y = display.Top - f.Size - 4;
                    f.Vx = (_rng.NextDouble() - 0.5) * 90; f.Vy = 55 + _rng.NextDouble() * 90;
                    break;
                case 4:
                    f.X = display.Right + f.Size + 4;
                    f.Y = display.Top + _rng.NextDouble() * display.Height;
                    f.Vx = -55 - _rng.NextDouble() * 90; f.Vy = (_rng.NextDouble() - 0.5) * 90;
                    break;
                default:
                    f.X = display.Left + _rng.NextDouble() * display.Width;
                    f.Y = display.Bottom + f.Size + 4;
                    f.Vx = (_rng.NextDouble() - 0.5) * 90; f.Vy = -55 - _rng.NextDouble() * 90;
                    break;
            }
            break;
        }
        var wind = WindVelocity(f.SwayPhase);
        f.Vx += wind.X * 0.35;
        f.Vy += wind.Y * 0.35;
    }

    private static int CountBits(int value)
    {
        int count = 0;
        for (; value != 0; value &= value - 1) count++;
        return count;
    }

    private static int PickSpriteIndex(double radius)
    {
        int diameter = Math.Clamp((int)Math.Round(radius * 2.0), SpriteDiameters[0], SpriteDiameters[^1]);
        int best = 0;
        int bestDelta = int.MaxValue;
        for (int i = 0; i < SpriteDiameters.Length; i++)
        {
            int delta = Math.Abs(SpriteDiameters[i] - diameter);
            if (delta < bestDelta) { bestDelta = delta; best = i; }
        }
        return best;
    }

    // ───────────────────────────── 落点采集 ─────────────────────────────

    private void SafeCollectSurfaces()
    {
        if (_disposed) return;
        try
        {
            lock (_collectLock)
            {
                if (_disposed) return;

                // Commit liveness only after a successful collection. An
                // exception must not leave all previous supports marked dead.
                _ctSkipped = 0;

                var list = new List<Surface>(64);
                var used = new HashSet<IntPtr>();
                CollectWindowSurfaces(list, used);
                CollectShellSurfaces(list, used);
                foreach (var s in _surfaceCache.Values) s.Alive = used.Contains(s.Handle);

                if (_surfaceCache.Count > 128)
                {
                    var stale = new List<IntPtr>();
                    foreach (var k in _surfaceCache.Keys)
                        if (!used.Contains(k)) stale.Add(k);
                    foreach (var k in stale) _surfaceCache.Remove(k);
                }

                foreach (var s in list) s.Alive = true;
                _surfaces = list.ToArray();
                if (_desktopGeometryChanged)
                {
                    _desktopGeometryChanged = false;
                    BuildSnowRidges();
                }
            }
        }
        catch
        {
            // 采集失败不应该影响动画，保留上一帧的表面
        }
    }

    private Surface GetOrCreate(IntPtr handle, int left, int top, int right, SurfaceKind kind)
    {
        if (_surfaceCache.TryGetValue(handle, out var s))
        {
            s.Left = left;
            s.Top = top;
            s.Right = right;
            s.Kind = kind;
            return s;
        }
        s = new Surface { Handle = handle, Left = left, Top = top, Right = right, Kind = kind };
        _surfaceCache[handle] = s;
        return s;
    }

    private void CollectWindowSurfaces(List<Surface> list, HashSet<IntPtr> used)
    {
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (vw <= 0 || vh <= 0) return;

        for (int i = 0; i < _layout.Displays.Length; i++)
        {
            var display = _layout.Displays[i];
            var key = i == 0 ? IntPtr.Zero : new IntPtr(-1000 - i);
            var bottom = GetOrCreate(key, display.Left, display.Bottom - 1, display.Right, SurfaceKind.ScreenBottom);
            list.Add(bottom);
            used.Add(key);
        }

        // EnumWindows 是从 z 序顶到底，这里记已经见过的更高层窗口，
        // 用来几何判断某个窗口的上沿是不是被压住了。
        // 不能用 WindowFromPoint——最上层的雪花覆盖窗会把所有点都吃掉。
        var obstacles = new List<WindowObstacle>(32);
        var shellRoots = new List<ShellRoot>();

        EnumWindows((h, _) =>
        {
            if (h == _ownHwnd) return true;
            if (!IsWindowVisible(h)) return true;
            if (IsIconic(h)) return true;
            string cls = GetClassName(h);
            bool isTray = cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
            if (IsCloaked(h) && !isTray) return true;
            // 点击穿透的窗口（Folia 抽屉歌词那种）不接雪：
            // 它本来就不该被「碰到」，雪落上去反而露馅。
            // 按住 Shift 取消穿透时这个标志会消失，那一瞬间起才开始堆。
            // The taskbar remains the only shell surface; other shell panels
            // are intentionally ignored.
            if (IsClickThrough(h) && !isTray) { _ctSkipped++; return true; }
            if (!TryGetBounds(h, out var r)) return true;

            int w = r.Right - r.Left;
            int ht = r.Bottom - r.Top;
            if (w < 48 || ht < 24) return true;
            if (cls is "Progman" or "WorkerW") return true;
            if (cls == "CEF-OSC-WIDGET")
            {
                GetWindowThreadProcessId(h, out int ownerPid);
                try
                {
                    using var owner = System.Diagnostics.Process.GetProcessById(ownerPid);
                    if (owner.ProcessName.Equals("NVIDIA Overlay", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch { }
            }
            shellRoots.Add(new ShellRoot(h, Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom),
                isTray ? ShellRole.Taskbar : ShellRole.Application));
            obstacles.Add(new WindowObstacle { Handle = h, Bounds = r,
                Visible = r.Right > r.Left && r.Bottom > r.Top, IsTaskbar = isTray });
            if (isTray ? !_settings.LandOnTaskbar : !_settings.LandOnWindows) return true;
            if (_probeWindows != null && !_probeWindows.Contains(h)) return true;

            // 顶到屏幕边缘的窗口（最大化 / 全屏）不当作落点，
            // 否则雪花刚生成就停住
            if (_layout.Displays.Any(d => r.Top <= d.Top + _virtualY + 1
                && r.Bottom > d.Top + _virtualY && r.Left <= d.Left + _virtualX + 1
                && r.Right >= d.Right + _virtualX - 1)) return true;

            var s = GetOrCreate(
                h,
                r.Left - _virtualX,
                r.Top - _virtualY,
                r.Right - _virtualX,
                isTray ? SurfaceKind.Taskbar : SurfaceKind.Window);
            s.OwnerHandle = IntPtr.Zero;
            s.Interior = false;
            s.Bottom = r.Bottom - _virtualY;
            list.Add(s);
            used.Add(h);
            return true;
        }, IntPtr.Zero);
        _obstacles = obstacles.ToArray();
        _shellRoots = shellRoots.ToArray();
    }

    /// <summary>上沿采样几个点，全部落在更高层窗口矩形里才算完全被压住。</summary>
    private static bool TopEdgeCovered(in RECT r, List<RECT> higher)
    {
        if (higher.Count == 0) return false;

        const int samples = 5;
        int width = r.Right - r.Left;
        if (width < samples) return false;

        int covered = 0;
        for (int i = 0; i < samples; i++)
        {
            int x = r.Left + (int)((i + 0.5) * width / samples);
            int y = r.Top;
            foreach (var o in higher)
            {
                if (x >= o.Left && x <= o.Right && y >= o.Top && y <= o.Bottom)
                {
                    covered++;
                    break;
                }
            }
        }
        // 只要还有一截露在外面就让它接雪，这样并排/错位排布的窗口都能各自堆
        return covered >= samples;
    }

    private static bool TryGetBounds(IntPtr h, out RECT rect)
    {
        if (DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>()) == 0)
            return true;
        return GetWindowRect(h, out rect);
    }

    private static bool IsCloaked(IntPtr h)
    {
        if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0)
            return cloaked != 0;
        return false;
    }

    /// <summary>鼠标穿透的窗口（WS_EX_TRANSPARENT）。</summary>
    private static bool IsClickThrough(IntPtr h)
    {
        long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
        return (ex & WS_EX_TRANSPARENT) != 0;
    }

    private static string GetClassName(IntPtr h)
    {
        var buf = new char[256];
        int n = Native.GetClassNameW(h, buf, buf.Length);
        return n > 0 ? new string(buf, 0, n) : string.Empty;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
        _shellScanner.Dispose();
        _desktopScanner.Dispose();
        if (_winEventHookLoc != IntPtr.Zero)
        {
            UnhookWinEvent(_winEventHookLoc);
            _winEventHookLoc = IntPtr.Zero;
        }
        if (_winEventHookFg != IntPtr.Zero)
        {
            UnhookWinEvent(_winEventHookFg);
            _winEventHookFg = IntPtr.Zero;
        }
        if (_winEventHookLifecycle != IntPtr.Zero)
        {
            UnhookWinEvent(_winEventHookLifecycle);
            _winEventHookLifecycle = IntPtr.Zero;
        }
        _winEventProc = null;
    }

    /// <summary>诊断用：落点、堆积、雪花分布。</summary>
    public string Describe()
    {
        var sb = new System.Text.StringBuilder();
        var surfaces = _surfaces;
        var flakes = _flakes;
        var st = _settings;
        sb.AppendLine($"screen={_screenW}x{_screenH} flakes={flakes.Length} surfaces={surfaces.Length}");
        sb.AppendLine($"settings density={st.Density} fps={st.Fps} melt={st.MeltSeconds} landWin={st.LandOnWindows} flakeSize={st.FlakeSize}");

        int win = 0, tray = 0, icon = 0, screen = 0;
        foreach (var s in surfaces)
        {
            switch (s.Kind)
            {
                case SurfaceKind.Taskbar: tray++; break;
                case SurfaceKind.Icon: icon++; break;
                case SurfaceKind.ScreenBottom: screen++; break;
                default: win++; break;
            }
        }
        sb.AppendLine($"kinds win={win} tray={tray} icon={icon} screen={screen}");
        foreach (var obstacle in _obstacles.Take(12))
        {
            GetWindowThreadProcessId(obstacle.Handle, out int pid);
            string process = "";
            try { using var p = System.Diagnostics.Process.GetProcessById(pid); process = p.ProcessName; } catch { }
            sb.AppendLine($"  obstacle class={GetClassName(obstacle.Handle)} process={process} rect={obstacle.Bounds.Left},{obstacle.Bounds.Top},{obstacle.Bounds.Right},{obstacle.Bounds.Bottom}");
        }

        int shown = 0;
        foreach (var s in surfaces)
        {
            if (shown++ >= 10) break;
            sb.AppendLine($"  surface kind={s.Kind} top={s.Top} left={s.Left} right={s.Right} hits={s.Hits}");
        }

        int falling = 0, settling = 0, detaching = 0;
        int[] bands = new int[8];
        foreach (ref readonly var f in flakes.AsSpan())
        {
            if (f.State == FlakeState.Inactive) continue;
            switch (f.State)
            {
                case FlakeState.Falling: falling++; break;
                case FlakeState.Detaching: detaching++; break;
                default: settling++; break;
            }
            int b = Math.Clamp((int)(f.Y / Math.Max(_screenH, 1) * bands.Length), 0, bands.Length - 1);
            bands[b]++;
        }
        sb.AppendLine($"falling={falling} settling={settling} detaching={detaching} findCalls={_findCalls} findHits={_findHits} pushed={_pushCount} released={_releaseCount} ctSkipped={_ctSkipped}");
        sb.AppendLine("ybands=" + string.Join(",", bands));
        return sb.ToString();
    }
}
