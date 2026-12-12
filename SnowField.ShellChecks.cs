namespace ZenSnow;

internal sealed partial class SnowField
{
    private static void RunShellChecks(Action<bool, string> check)
    {
        using var field = new SnowField(new SnowSettings { LandOnIcons = true }, IntPtr.Zero);
        field.SetBounds(800, 600, 0, 0);
        var owner = new IntPtr(901);
        var control = new Surface
        {
            Handle = new IntPtr(-8001), OwnerHandle = owner, Kind = SurfaceKind.StatusBar,
            Left = 200, Right = 300, Top = 380, Bottom = 410, Alive = true, Interior = true,
            OwnerBounds = new Rectangle(100, 200, 400, 350),
            OwnerOffset = new Rectangle(100, 180, 100, 30),
        };
        field._surfaces = new[] { control };
        field._obstacles = new[]
        {
            new WindowObstacle { Handle = owner, Visible = true,
                Bounds = new Native.RECT { Left = 100, Top = 200, Right = 500, Bottom = 550 } },
            new WindowObstacle { Handle = new IntPtr(902), Visible = true,
                Bounds = new Native.RECT { Left = 0, Top = 0, Right = 800, Bottom = 600 } },
        };
        check(field.FindSurface(250, 250, 360, 390) == control,
            "a shell child is not occluded by its own full-size host or lower windows");
        Span<RectangleF> pieces = stackalloc RectangleF[64];
        check(field.GetVisiblePieces(new RectangleF(240, 370, 20, 9), pieces, control) == 1,
            "interior snow renders on its real owner plane rather than its synthetic identity");
        var falling = new Flake { X = 250, Y = 370, AirPlane = control };
        check(field.IsFlakeVisible(in falling), "local snowfall remains visible inside its shell host");
        field._obstacles = new[]
        {
            new WindowObstacle { Handle = new IntPtr(903), Visible = true,
                Bounds = new Native.RECT { Left = 240, Top = 300, Right = 400, Bottom = 450 } },
            field._obstacles[0],
        };
        check(field.FindSurface(250, 250, 360, 390) == null
            && field.GetVisiblePieces(new RectangleF(245, 370, 10, 9), pieces, control) == 0
            && !field.IsFlakeVisible(in falling),
            "a higher real window covers both local snowfall and the shell child's bank");
        field._obstacles = Array.Empty<WindowObstacle>();
        check(field.GetVisiblePieces(new RectangleF(95, 220, 10, 10), pieces, control) == 1
            && pieces[0].Left == 100 && pieces[0].Width == 5,
            "interior snow is clipped at the host boundary");

        field.RefreshOwnedSurface(control, new Native.RECT { Left = -100, Top = 100, Right = 300, Bottom = 450 });
        check(control.Left == 0 && control.Top == 280 && control.OwnerBounds.Left == -100,
            "child support follows host motion continuously, including negative screen positions");
        control.Left = 200; control.Right = 300; control.Top = 380;
        control.OwnerBounds = new Rectangle(100, 200, 400, 350);
        control.Alive = false;
        field.UpdateFalling(ref falling, 0.02, 800, 600);
        check(falling.State == FlakeState.Inactive && falling.AirPlane == null,
            "closing a shell host clears its airborne local snow");
        control.Alive = true;

        var icon = new Surface
        {
            Handle = new IntPtr(-8002), Kind = SurfaceKind.Icon, Alive = true,
            Left = 30, Right = 110, Top = 130, Bottom = 160,
        };
        field._surfaces = new[] { icon };
        field._obstacles = new[]
        {
            new WindowObstacle { Handle = new IntPtr(904), Visible = true,
                Bounds = new Native.RECT { Left = 200, Top = 0, Right = 800, Bottom = 600 } },
        };
        check(field.FindSurface(70, 70, 100, 140) == icon,
            "an exposed desktop label catches snow while the screen centre is covered");
        field._obstacles[0].Bounds.Left = 0;
        check(field.FindSurface(70, 70, 100, 140) == null,
            "covering a desktop label prevents snow from landing through the application");

        field._surfaces = new[] { control };
        field._obstacles = Array.Empty<WindowObstacle>();
        field._flakes = Enumerable.Repeat(new Flake { State = FlakeState.Inactive }, 64).ToArray();
        control.EmissionCredit = 1;
        field.EmitInteriorSnow(0.02);
        var local = field._flakes.Single(f => f.State == FlakeState.Falling);
        check(local.AirPlane == control && local.Y < control.Top
            && local.Y > control.OwnerBounds.Top && local.SettleLife == field.Settings.MeltSeconds,
            "vertical trays and status bars receive light, bounded local snowfall");
        field.UpdateFalling(ref local, 0.1, 800, 600);
        check(local.AirPlane == control, "local snow retains its owner plane during gravity integration");
        control.Alive = false;
        field.UpdateFalling(ref local, 0.02, 800, 600);
        check(local.State == FlakeState.Inactive, "hiding a support cannot leave ghost local snowfall");

        var roundTrip = new SnowSettings
        {
            LandOnIcons = true, LandOnTaskbar = false, LandOnStatusBars = false,
        }.Clone();
        check(roundTrip.LandOnIcons && !roundTrip.LandOnTaskbar
            && !roundTrip.LandOnStatusBars,
            "desktop, tray and status-bar switches persist independently");

        field._surfaces = Enumerable.Range(0, 40).Select(i => new Surface
        {
            Handle = new IntPtr(4000 + i), Left = i * 19 - 30, Right = i * 19 + 20,
            Top = 160 + (i % 5) * 40, Bottom = 500, Alive = true, Kind = SurfaceKind.Icon,
        }).ToArray();
        field._seen.Clear();
        field.SyncSurfaces(0.02);
        bool same = true;
        for (int i = 0; i < 240; i++)
        {
            double x = (i * 137 % 850) - 25;
            var indexed = field.FindSurface(x, x + (i % 7) * 15, 50, 520);
            field._collisionSource = null;
            var brute = field.FindSurface(x, x + (i % 7) * 15, 50, 520);
            same &= indexed == brute;
            field._collisionSource = field._surfaces;
        }
        check(same, "collision columns match exhaustive first contact across labels, long paths and edge columns");
        var mover = field._surfaces[0];
        mover.Kind = SurfaceKind.Window;
        mover.Left = -80; mover.Right = -10; mover.Top = 100; mover.Bottom = 500;
        field.SyncSurfaces(0.02);
        mover.Left = 700; mover.Right = 770;
        field.SyncSurfaces(0.02);
        var probe = new Flake { X = 420, Y = 400 };
        var swept = field.FirstContact(in probe, 420, 400, 420, 400, null, 0);
        field._collisionSource = null;
        var exhaustive = field.FirstContact(in probe, 420, 400, 420, 400, null, 0);
        check(swept == exhaustive && swept?.Surface == mover && swept?.Side == 1,
            "spatial lookup preserves a fast side sweep crossing many columns");

        var taskbar = new ShellRoot(new IntPtr(957), new Rectangle(0, 1460, 2560, 140),
            ShellRole.Taskbar);
        var taskbarBounds = ShellSurfaceScanner.TaskbarBounds(taskbar);
        check((taskbarBounds.Width >= 80 && taskbarBounds.Height <= 220)
            || (taskbarBounds.Height >= 80 && taskbarBounds.Width <= 220),
            $"a transparent taskbar without usable accessibility children falls back to native bar geometry: {taskbarBounds}");

        using var desktopField = new SnowField(new SnowSettings(), IntPtr.Zero);
        desktopField.SetBounds(800, 600, 0, 0);
        var windowBank = new Surface
        {
            Handle = new IntPtr(958), Kind = SurfaceKind.Window, Alive = true,
            Left = 100, Right = 500, Top = 200, Bottom = 500,
        };
        desktopField._surfaces = new[] { windowBank };
        desktopField._flakes = new[]
        {
            new Flake { State = FlakeState.Settling, LandedOn = windowBank,
                OffsetX = 120, OffsetY = -3, X = 220, Y = 197, SettleLife = 60, SettleTime = 8 },
        };
        desktopField.SetDesktopRevealed(true);
        check(!windowBank.Alive && desktopField._flakes[0].State == FlakeState.Falling
            && desktopField._flakes[0].LandedOn == null && desktopField._flakes[0].Y == 196
            && desktopField._flakes[0].SettleTime == 8,
            "Win+D immediately releases window banks instead of leaving a frozen ridge at the old position");
        desktopField.SetDesktopRevealed(false);
        check(!desktopField._desktopRevealed,
            "restoring application windows returns the reveal state to normal");
    }

    internal void WriteShellDiagnostics()
    {
        var snapshot = _shellScanner.Snapshot;
        var desktop = _desktopScanner.Snapshot;
        Log.Info($"DESKTOP SNAPSHOT: generation={desktop?.Generation} labels={desktop?.Edges.Length}"
            + $" banks={_desktopBanks.Length} joined={_desktopBanks.Count(e => e.Members?.Length > 1)}"
            + $" workMs={desktop?.WorkMs:F2} ageMs={(desktop == null ? -1 : System.Diagnostics.Stopwatch.GetElapsedTime(desktop.Timestamp).TotalMilliseconds):F0}"
            + $" passThroughDeposits={_desktopDepositCount}");
        foreach (var row in _surfaces.Where(s => s.Kind == SurfaceKind.Icon).GroupBy(s => s.Top).OrderBy(g => g.Key))
            Log.Info($"DESKTOP ROW: top={row.Key} banks={row.Count()} deposits={row.Sum(s => s.Hits)}"
                + $" attached={_flakes.Count(f => f.State == FlakeState.Settling && f.LandedOn?.Kind == SurfaceKind.Icon && f.LandedOn.Top == row.Key)}");
        Log.Info($"SHELL SNAPSHOT: generation={snapshot?.Generation} edges={snapshot?.Edges.Length}"
            + $" workMs={snapshot?.WorkMs:F2} ageMs={(snapshot == null ? -1 : System.Diagnostics.Stopwatch.GetElapsedTime(snapshot.Timestamp).TotalMilliseconds):F0}");
        foreach (var group in _surfaces.GroupBy(s => s.Kind))
            Log.Info($"SHELL GEOMETRY: kind={group.Key} count={group.Count()} alive={group.Count(s => s.Alive)}"
                + $" hits={group.Sum(s => s.Hits)} bankCells={group.Sum(s => s.SnowHeights.Count(h => h > 0.08))}");
        foreach (var root in _shellRoots.Where(r => r.Role != ShellRole.Application))
            Log.Info($"SHELL HOST: class={GetClassName(root.Handle)} role={root.Role} bounds={root.Bounds}");
        foreach (var support in _surfaces.Where(s => s.Kind is SurfaceKind.Icon or SurfaceKind.Taskbar
            or SurfaceKind.ShellControl).Take(6))
            Log.Info($"SHELL EDGE: kind={support.Kind} rect={support.Left},{support.Top},{support.Right},{support.Bottom} owner={GetClassName(support.RenderOwner)}");
    }

    internal (int Supports, int Hits, int Attached, int Top) InspectShellProbe(IntPtr owner)
    {
        int supports = 0, hits = 0, attached = 0, top = 0;
        foreach (var support in _surfaces)
        {
            if (support.Kind != SurfaceKind.StatusBar || support.RenderOwner != owner || !support.Alive) continue;
            supports++; hits += support.Hits; top = support.Top;
        }
        foreach (ref readonly var f in _flakes.AsSpan())
            if (f.State == FlakeState.Settling && f.LandedOn?.Kind == SurfaceKind.StatusBar
                && f.LandedOn.RenderOwner == owner) attached++;
        return (supports, hits, attached, top);
    }
}
