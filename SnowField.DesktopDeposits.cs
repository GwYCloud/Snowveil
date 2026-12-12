namespace ZenSnow;

internal sealed partial class SnowField
{
    private readonly record struct SurfaceDeposit(Flake Source, Contact Contact);
    private readonly List<SurfaceDeposit> _desktopDeposits = new(64);
    private int _desktopDepositCount;

    private void QueueDesktopDeposit(ref Flake source, double x0, double y0, double x1, double y1,
        double fromTime, double toTime)
    {
        QueueSurfaceDeposit(ref source, x0, y0, x1, y1, fromTime, toTime, SurfaceKind.Icon);
    }

    private void QueueTaskbarDeposit(ref Flake source, double x0, double y0, double x1, double y1,
        double fromTime, double toTime)
    {
        QueueSurfaceDeposit(ref source, x0, y0, x1, y1, fromTime, toTime, SurfaceKind.Taskbar);
    }

    private void QueueSurfaceDeposit(ref Flake source, double x0, double y0, double x1, double y1,
        double fromTime, double toTime, SurfaceKind kind)
    {
        bool enabled = kind switch
        {
            SurfaceKind.Icon => _settings.LandOnIcons,
            SurfaceKind.Window => _settings.LandOnWindows,
            SurfaceKind.Taskbar or SurfaceKind.ShellControl => _settings.LandOnTaskbar,
            _ => false,
        };
        if (!enabled || source.LooseSnow || y1 <= y0 || toTime <= fromTime) return;
        var hit = FirstContact(in source, x0, y0, x1, y1, source.LastDepositedOn, fromTime,
            topsOnly: true, toTime: toTime, desktopLabelsOnly: kind == SurfaceKind.Icon,
            windowsOnly: kind == SurfaceKind.Window,
            shellSurfacesOnly: kind is SurfaceKind.Taskbar or SurfaceKind.ShellControl);
        if (hit is not { } contact) return;
        // A growing bank must not repeatedly collect from the same passing
        // flake while it is still inside the bank's visual height.
        source.LastDepositedOn = contact.Surface;
        if (_desktopDeposits.Count >= 64 || contact.Surface.DepositCredit < 1) return;
        contact.Surface.DepositCredit--;
        _desktopDeposits.Add(new SurfaceDeposit(source, contact));
    }

    private void EmitDesktopDeposits()
    {
        if (_desktopDeposits.Count == 0) return;
        try
        {
            int free = 0;
            foreach (ref readonly var f in _flakes.AsSpan())
                if (f.State == FlakeState.Inactive) free++;
            // Ordinary emission runs first. Decorative banks cannot use the
            // final reserve and starve the continuing snowfall.
            int available = Math.Min(_desktopDeposits.Count, free - Math.Max(16, _emitterDensity));
            int scanned = 0;
            foreach (var request in _desktopDeposits)
            {
                if (available <= 0) break;
                var s = request.Contact.Surface;
                bool enabled = s.Kind switch
                {
                    SurfaceKind.Icon => _settings.LandOnIcons,
                    SurfaceKind.Window => _settings.LandOnWindows,
                    SurfaceKind.Taskbar or SurfaceKind.ShellControl => _settings.LandOnTaskbar,
                    _ => false,
                };
                if (!s.Alive || !enabled) continue;
                while (scanned++ < _flakes.Length)
                {
                    int index = _freeCursor++ % _flakes.Length;
                    if (_flakes[index].State != FlakeState.Inactive) continue;
                    var deposit = request.Source;
                    deposit.SettleTime = deposit.SettleLife = 0;
                    deposit.LastDepositedOn = null;
                    AttachAt(ref deposit, request.Contact);
                    deposit.X = s.Left + deposit.OffsetX;
                    deposit.Y = s.Top + deposit.OffsetY;
                    deposit.FlowVx = 0;
                    _flakes[index] = deposit;
                    _desktopDepositCount++;
                    available--;
                    break;
                }
            }
            _freeCursor %= Math.Max(1, _flakes.Length);
        }
        finally { _desktopDeposits.Clear(); }
    }
}
