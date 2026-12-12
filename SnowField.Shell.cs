using System.Diagnostics;
using static ZenSnow.Native;

namespace ZenSnow;

internal sealed partial class SnowField
{
    private readonly ShellSurfaceScanner _shellScanner = new();
    private readonly ShellSurfaceScanner _desktopScanner = new(desktopOnly: true);
    private ShellRoot[] _shellRoots = Array.Empty<ShellRoot>();
    private ShellSnapshot? _appliedShellSnapshot;
    private ShellSnapshot? _appliedDesktopSnapshot;
    private ShellEdge[] _desktopBanks = Array.Empty<ShellEdge>();
    private bool _desktopGeometryChanged;
    private int _shellGeneration;
    private double _lastShellRequest = double.NegativeInfinity;

    internal bool IsShellWindow(IntPtr handle) =>
        GetClassName(handle) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    internal static bool IsDecorativeOverlay(IntPtr handle)
    {
        if (GetClassName(handle) != "CEF-OSC-WIDGET") return false;
        GetWindowThreadProcessId(handle, out int pid);
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName.Equals("NVIDIA Overlay", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private void CollectShellSurfaces(List<Surface> list, HashSet<IntPtr> used)
    {
        if (_probeWindows != null) return;
        double now = _clock.Elapsed.TotalMilliseconds;
        if (now - _lastShellRequest >= 400)
        {
            _lastShellRequest = now;
            _shellScanner.Request(new ShellScanRequest(_shellGeneration, _settings.LandOnIcons,
                _settings.LandOnTaskbar, _settings.LandOnStatusBars, _shellRoots));
            _desktopScanner.Request(new ShellScanRequest(_shellGeneration, _settings.LandOnIcons,
                false, false, Array.Empty<ShellRoot>()));
        }
        var desktop = _desktopScanner.Snapshot;
        bool newDesktopSnapshot = !ReferenceEquals(_appliedDesktopSnapshot, desktop);
        _appliedDesktopSnapshot = desktop;
        if (_settings.LandOnIcons && DesktopSnapshotUsable(desktop, _shellGeneration))
        {
            var banks = newDesktopSnapshot ? DesktopLabelBanks.Merge(desktop!.Edges, _desktopBanks) : _desktopBanks;
            ApplyDesktopBanks(banks, list, used);
            _desktopBanks = banks;
        }
        var snapshot = _shellScanner.Snapshot;
        _appliedShellSnapshot = snapshot;
        if (snapshot == null || snapshot.Generation != _shellGeneration
            || Stopwatch.GetElapsedTime(snapshot.Timestamp).TotalSeconds > 2) return;
        foreach (var edge in snapshot.Edges)
        {
            if (!EnabledShellKind(edge.Kind) || !IsWindowVisible(edge.Owner) || IsIconic(edge.Owner))
                continue;
            if (IsCloaked(edge.Owner)) continue;
            if (edge.Kind != SurfaceKind.Icon && !_shellRoots.Any(r => r.Handle == edge.Owner)) continue;
            var key = new IntPtr(edge.Id);
            if (!used.Add(key)) continue;
            var bounds = edge.Bounds;
            var s = GetOrCreate(key, bounds.Left - _virtualX, bounds.Top - _virtualY,
                bounds.Right - _virtualX, edge.Kind);
            s.Bottom = bounds.Bottom - _virtualY;
            s.OwnerHandle = edge.Owner;
            s.Interior = edge.Interior;
            s.OwnerOffset = new Rectangle(bounds.X - edge.OwnerBounds.X, bounds.Y - edge.OwnerBounds.Y,
                bounds.Width, bounds.Height);
            s.OwnerBounds = edge.OwnerBounds;
            s.OwnerBounds.Offset(-_virtualX, -_virtualY);
            if (!list.Contains(s)) list.Add(s);
        }
    }

    internal static bool DesktopSnapshotUsable(ShellSnapshot? snapshot, int generation) =>
        snapshot != null && snapshot.Generation == generation
        && Stopwatch.GetElapsedTime(snapshot.Timestamp).TotalSeconds <= 2;

    private bool EnabledShellKind(SurfaceKind kind) => kind switch
    {
        SurfaceKind.Icon => _settings.LandOnIcons,
        SurfaceKind.Taskbar => _settings.LandOnTaskbar,
        SurfaceKind.ShellControl => _settings.LandOnTaskbar,
        SurfaceKind.StatusBar => _settings.LandOnStatusBars,
        _ => true,
    };

    private void RefreshOwnedSurface(Surface s, RECT owner)
    {
        s.OwnerBounds = Rectangle.FromLTRB(owner.Left - _virtualX, owner.Top - _virtualY,
            owner.Right - _virtualX, owner.Bottom - _virtualY);
        s.Left = s.OwnerBounds.Left + s.OwnerOffset.Left;
        s.Top = s.OwnerBounds.Top + s.OwnerOffset.Top;
        s.Right = s.Left + s.OwnerOffset.Width;
        s.Bottom = s.Top + s.OwnerOffset.Height;
        s.Alive = EnabledShellKind(s.Kind);
    }

    internal static Surface? SnowPlane(in Flake f) =>
        f.AirPlane is { Alive: true } plane ? plane
        : f.LooseSnow && f.ReleasedFrom is { Alive: true } released
            && released.Kind is not (SurfaceKind.Taskbar or SurfaceKind.ShellControl) ? released : null;

    private void EmitInteriorSnow(double dt)
    {
        if (_probeWindows != null || _flakes.Length == 0) return;
        int budget = 16;
        foreach (var s in _surfaces)
        {
            if (!s.Alive || !s.Interior || s.Right <= s.Left) continue;
            // A light local emitter lets a vertical tray or an application's
            // status bar receive snow despite the owning window's outer top.
            double rate = Math.Min(2, _settings.Density / 520.0 * (s.Right - s.Left) / 65 * 0.35);
            s.EmissionCredit = Math.Min(2, s.EmissionCredit + dt * rate);
            if (s.EmissionCredit < 1 || budget <= 0) continue;
            double x = s.Left + _rng.NextDouble() * (s.Right - s.Left);
            if (!IsExposed(s, x)) { s.EmissionCredit = 0; continue; }
            double y = s.Top - SnowContactDepth(s, x - s.Left) - 12 - _rng.NextDouble() * 18;
            if (y < s.OwnerBounds.Top + 2) { s.EmissionCredit = 0; continue; }
            for (int i = 0; i < _flakes.Length; i++)
            {
                int index = _freeCursor++ % _flakes.Length;
                if (_flakes[index].State != FlakeState.Inactive) continue;
                ref var f = ref _flakes[index];
                Respawn(ref f, scattered: false);
                f.X = x; f.Y = y;
                f.Vy = 28 + _rng.NextDouble() * 22;
                f.AirPlane = s.ConfinesSnow ? s : null;
                f.LooseSnow = s.ConfinesSnow;
                f.SettleLife = _settings.MeltSeconds;
                s.EmissionCredit--;
                budget--;
                break;
            }
            _freeCursor %= _flakes.Length;
        }
    }
}
