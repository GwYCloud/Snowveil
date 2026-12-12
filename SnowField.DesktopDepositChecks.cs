namespace ZenSnow;

internal sealed partial class SnowField
{
    private static void RunDesktopDepositChecks(Action<bool, string> check)
    {
        using var field = new SnowField(new SnowSettings
        {
            LandOnIcons = true, Wind = 0, Density = 20, SnowDepth = 14, MeltSeconds = 60,
        }, IntPtr.Zero);
        field.SetBounds(900, 700, 0, 0);
        var labels = Enumerable.Range(0, 3).Select(i => new Surface
        {
            Handle = new IntPtr(-9700 - i), Kind = SurfaceKind.Icon,
            Left = 120, Right = 360, Top = 150 + i * 110, Bottom = 185 + i * 110, Alive = true,
        }).ToArray();
        var window = new Surface
        {
            Handle = new IntPtr(9750), Kind = SurfaceKind.Window,
            Left = 100, Right = 450, Top = 520, Bottom = 650, Alive = true,
        };
        field._surfaces = labels.Append(window).ToArray();
        field._obstacles = Array.Empty<WindowObstacle>();
        field._flakes = Enumerable.Repeat(new Flake { State = FlakeState.Inactive }, 320).ToArray();
        for (int i = 0; i < 32; i++)
            field._flakes[i] = new Flake
            {
                State = FlakeState.Falling, X = 160 + i * 3, Y = 60, Vy = 118,
                Size = 2, BaseAlpha = 1, SwayPhase = 0.5,
            };
        field._freeCursor = 32;
        field.SyncSurfaces(1.0 / 60);
        for (int i = 0; i < 120; i++) field.AdvanceFlakes(1.0 / 60);
        check(field._flakes.Take(32).All(f => f.State == FlakeState.Falling && !f.LooseSnow)
            && Math.Abs(field._flakes[0].Y - 296) < 0.00001
            && Math.Abs(field._flakes[0].Vy - 118) < 0.00001,
            "all atmospheric flakes cross two stacked label rows without being consumed, slowed or deflected");
        check(labels.Take(2).All(s => s.Hits > 0)
            && field._flakes.Any(f => f.State == FlakeState.Settling && f.LandedOn == labels[0])
            && field._flakes.Any(f => f.State == FlakeState.Settling && f.LandedOn == labels[1]),
            "both upper and lower name rows accumulate snow from the same continuing stream");
        for (int i = 0; i < 240; i++) field.AdvanceFlakes(1.0 / 60);
        check(field._flakes.Take(32).All(f => f.State == FlakeState.Settling && f.LandedOn == window)
            && labels.All(s => s.Hits > 0),
            "three dense icon rows leave the full original snowfall available for a real lower window");
        check(field._flakes.Where(f => f.State == FlakeState.Settling
                && f.LandedOn?.Kind == SurfaceKind.Icon)
            .All(f => f.LooseSnow && f.SettleLife == 60 && f.SettleTime >= 0 && f.SettleTime < 6),
            "decorative deposits enter the normal snow bank, slide and melt lifecycle");

        field._surfaces = new[] { labels[0] };
        field._collisionSource = null;
        field._obstacles = Array.Empty<WindowObstacle>();
        Array.Clear(labels[0].SnowHeights);
        labels[0].DepositCredit = 2;
        var source = new Flake { State = FlakeState.Falling, X = 200, Y = 145, Size = 2 };
        field._desktopDeposits.Clear();
        for (int i = 0; i < 30; i++)
            field.QueueDesktopDeposit(ref source, 200, 145, 200, 151, 0, 1);
        check(field._desktopDeposits.Count == 1 && labels[0].DepositCredit == 1
            && source.State == FlakeState.Falling && !source.LooseSnow,
            "a passing flake deposits at most once on a name even while a bank grows around it");
        field._desktopDeposits.Clear();
        source.LastDepositedOn = null;
        source.LooseSnow = true;
        field.QueueDesktopDeposit(ref source, 200, 145, 200, 151, 0, 1);
        field.ResolveMotion(ref source, 200, 151, 0.02, null);
        check(field._desktopDeposits.Count == 0 && source.State == FlakeState.Falling && source.Y == 151,
            "sliding or thrown loose snow passes labels without recursively creating more snow");

        source.LooseSnow = false;
        source.LastDepositedOn = null;
        field._obstacles = new[]
        {
            new WindowObstacle { Handle = new IntPtr(9760), Visible = true,
                Bounds = new Native.RECT { Left = 100, Top = 80, Right = 400, Bottom = 400 } },
        };
        field.QueueDesktopDeposit(ref source, 200, 145, 200, 151, 0, 1);
        check(field._desktopDeposits.Count == 0,
            "covered names never collect decorative snow through an application window");
        field._obstacles = Array.Empty<WindowObstacle>();
        field.QueueDesktopDeposit(ref source, 200, 145, 200, 151, 0, 1);
        field._flakes = Enumerable.Repeat(new Flake { State = FlakeState.Inactive }, 20).ToArray();
        field.EmitDesktopDeposits();
        check(field._flakes.All(f => f.State == FlakeState.Inactive) && field._desktopDeposits.Count == 0,
            "decorative deposits yield to the reserved snowfall slots when the particle pool is full");
        labels[0].DepositCredit = 2;
        source.LastDepositedOn = null;
        field.QueueDesktopDeposit(ref source, 200, 145, 200, 151, 0, 1);
        labels[0].Alive = false;
        field._flakes = Enumerable.Repeat(new Flake { State = FlakeState.Inactive }, 80).ToArray();
        field.EmitDesktopDeposits();
        check(field._flakes.All(f => f.State == FlakeState.Inactive),
            "a hidden or deleted label cannot receive a queued ghost deposit");

        // A stable half-stream split lets atmospheric snow leave a small bank
        // on a real window while continuing down to lower windows.
        int passThrough = 0;
        for (int i = 0; i < 400; i++)
        {
            var grain = new Flake { SwayPhase = (i + 0.5) * Math.PI * 2 / 400 };
            field.Respawn(ref grain, scattered: false);
            passThrough += grain.PassThroughWindows ? 1 : 0;
        }
        check(passThrough is >= 150 and <= 250,
            $"fresh snow uses a stable near-half window pass-through split: {passThrough}/400");

        var upperWindow = new Surface
        {
            Handle = new IntPtr(9801), Kind = SurfaceKind.Window,
            Left = 100, Right = 500, Top = 150, Bottom = 400, Alive = true,
        };
        field._surfaces = new[] { upperWindow };
        field._obstacles = Array.Empty<WindowObstacle>();
        field._flakes = Enumerable.Repeat(new Flake { State = FlakeState.Inactive }, 80).ToArray();
        field._freeCursor = 1;
        var passing = new Flake
        {
            State = FlakeState.Falling, X = 220, Y = 100, Vy = 120,
            Size = 2, SwayPhase = 0.5, PassThroughWindows = true,
        };
        field.ResolveMotion(ref passing, 220, 220, 1.0 / 60, null);
        check(passing.State == FlakeState.Falling && passing.Y == 220,
            "pass-through atmospheric snow keeps falling through a real window");
        field.EmitDesktopDeposits();
        check(field._flakes.Any(f => f.State == FlakeState.Settling
                && f.LandedOn == upperWindow),
            "pass-through atmospheric snow leaves a settled deposit on the window top");

        var stopping = new Flake
        {
            State = FlakeState.Falling, X = 320, Y = 100, Vy = 120,
            Size = 2, SwayPhase = 1.5, PassThroughWindows = false,
        };
        field.ResolveMotion(ref stopping, 320, 220, 1.0 / 60, null);
        check(stopping.State == FlakeState.Settling && stopping.LandedOn == upperWindow,
            "the other half of atmospheric snow still stops on the window");

        foreach (var kind in new[] { SurfaceKind.Taskbar, SurfaceKind.ShellControl })
        {
            var tray = new Surface
            {
                Handle = new IntPtr(9850 + (int)kind), Kind = kind, Alive = true,
                Left = 700, Right = 890, Top = 300, Bottom = 650, Interior = true,
                OwnerBounds = new Rectangle(700, 0, 190, 700),
            };
            field._surfaces = new[] { tray };
            field._collisionSource = null;
            field._obstacles = Array.Empty<WindowObstacle>();
            field._flakes = Enumerable.Repeat(new Flake { State = FlakeState.Inactive }, 80).ToArray();
            field._desktopDeposits.Clear();
            var crossing = new Flake
            {
                State = FlakeState.Falling, X = 850, Y = 350, Vx = -200, Size = 2,
            };
            field.ResolveMotion(ref crossing, 650, 350, 0.02, null);
            check(crossing.State == FlakeState.Falling && crossing.X == 650 && crossing.Vx == -200,
                $"ordinary snow crosses a right-side {kind} without collision or velocity change");
            crossing.X = 800; crossing.Y = 270;
            field.ResolveMotion(ref crossing, 800, 320, 0.02, null);
            field.EmitDesktopDeposits();
            check(crossing.State == FlakeState.Falling && crossing.Y == 320
                && field._flakes.Any(f => f.State == FlakeState.Settling && f.LandedOn == tray),
                $"{kind} collects a decorative bank without stopping the original atmospheric flake");
            var deposit = field._flakes.First(f => f.State == FlakeState.Settling);
            check(deposit.AirPlane == null && !tray.ConfinesSnow
                && SnowPlane(new Flake { LooseSnow = true, ReleasedFrom = tray }) == null,
                $"{kind} snow is free to leave its host after release");
            field.ResolveFreeDriftMotion(ref crossing, 650, 350, 0.02);
            check(crossing.X == 650 && crossing.Y == 350 && crossing.State == FlakeState.Falling,
                $"free drift passes through {kind} without reflection or accumulation");
            field._flakes = Enumerable.Repeat(new Flake { State = FlakeState.Inactive }, 80).ToArray();
            tray.EmissionCredit = 1;
            field.EmitInteriorSnow(0.02);
            var local = field._flakes.Single(f => f.State == FlakeState.Falling);
            local.X = 650; local.Y = 350;
            field.UpdateFalling(ref local, 0.02, 900, 700);
            check(local.State == FlakeState.Falling && local.AirPlane == null && !local.LooseSnow,
                $"local {kind} snowfall can leave the taskbar host and feed decorative deposits");
        }
    }
}
