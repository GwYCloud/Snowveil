namespace ZenSnow;

internal sealed partial class SnowField
{
    private static void RunNaturalSnowChecks(Action<bool, string> check)
    {
        using var field = new SnowField(new SnowSettings { Wind = 2, WindDirection = 180 }, IntPtr.Zero);
        field.SetBounds(8000, 2000, 0, 0);
        field._surfaces = Array.Empty<Surface>();
        field._obstacles = Array.Empty<WindowObstacle>();
        int vertical = 0, leftward = 0;
        var velocities = new HashSet<int>();
        for (int sample = 0; sample < 360; sample++)
        {
            var flake = new Flake { State = FlakeState.Falling, X = 4000, Y = 100,
                Size = 3, Vy = 118, SwayPhase = (sample + 0.5) * Math.PI * 2 / 360, SwayFreq = 1.4 };
            for (int i = 0; i < 180; i++) field.UpdateFalling(ref flake, 1.0 / 120, 8000, 2000);
            if (flake.Vy > 0 && Math.Abs(flake.Vx) < flake.Vy * 0.15) vertical++;
            if (flake.Vx < -45) leftward++;
            velocities.Add((int)Math.Round(flake.Vx));
        }
        check(vertical >= 65 && leftward >= 240 && velocities.Count > 75,
            $"sideways wind retains diverse paths and sheltered vertical snow: vertical={vertical}/360 left={leftward}/360 speeds={velocities.Count}");
        var sheltered = new Flake { SwayPhase = 0.1 * Math.PI * 2 };
        field.SpawnInWind(ref sheltered, new Rectangle(0, 0, 8000, 2000), false);
        check(Math.Abs(sheltered.Vx) < 10 && sheltered.Vy > 40,
            "sheltered flakes enter with their own nearly vertical velocity");
        var wind0 = field.WindVelocity(3);
        field._time += 1.0 / 120;
        var wind1 = field.WindVelocity(3);
        check(Math.Abs(wind0.X - wind1.X) < 1 && Math.Abs(wind0.Y - wind1.Y) < 1,
            "direction variation evolves smoothly rather than choosing a random angle each frame");

        using var free = new SnowField(new SnowSettings
        {
            FreeDriftMode = true, FreeDriftSides = 15, Wind = 0, FallRandomness = 1,
        }, IntPtr.Zero);
        free.SetBounds(800, 600, 0, 0);
        free._surfaces = Array.Empty<Surface>();
        free._obstacles = Array.Empty<WindowObstacle>();
        var bouncing = new Flake
        {
            State = FlakeState.Falling, X = 2, Y = 300, Vx = -120, Vy = 0,
            Size = 4, SwayPhase = 1.4, SwayFreq = 1.2,
        };
        free.UpdateFalling(ref bouncing, 1.0 / 60, 800, 600);
        check(bouncing.State == FlakeState.Falling && bouncing.X >= 0
            && bouncing.X <= 800 && bouncing.Vx > 0,
            "free drift reflects from the virtual desktop edge instead of leaving the screen");
        var freeSupport = new Surface
        {
            Handle = new IntPtr(602), Alive = true, Kind = SurfaceKind.Window,
            Left = 220, Right = 580, Top = 260, Bottom = 560,
        };
        free._surfaces = new[] { freeSupport };
        free._obstacles = new[] { new WindowObstacle
        {
            Handle = freeSupport.Handle, Visible = true,
            Bounds = new Native.RECT { Left = 220, Right = 580, Top = 260, Bottom = 560 },
        } };
        var freeCatch = new Flake
        {
            State = FlakeState.Falling, X = 400, Y = 200, Vx = 0, Vy = 300,
            Size = 3, SwayPhase = 2.2, SwayFreq = 1.1,
        };
        for (int i = 0; i < 90 && freeCatch.State == FlakeState.Falling; i++)
            free.UpdateFalling(ref freeCatch, 1.0 / 60, 800, 600);
        check(freeCatch.State == FlakeState.Falling && freeCatch.LandedOn == null
            && freeCatch.Y < freeSupport.Top,
            "free drift keeps window-top collision but reflects without accumulating");
        var freeFloor = new Surface
        {
            Handle = new IntPtr(603), Alive = true, Kind = SurfaceKind.ScreenBottom,
            Left = 0, Right = 800, Top = 598, Bottom = 600,
        };
        var freeTray = new Surface
        {
            Handle = new IntPtr(604), Alive = true, Kind = SurfaceKind.Taskbar,
            Left = 760, Right = 800, Top = 0, Bottom = 600,
        };
        free._surfaces = new[] { freeSupport, freeFloor, freeTray };
        var freeBoundary = new Flake
        {
            State = FlakeState.Falling, X = 400, Y = 520, Vx = 0, Vy = 260,
            Size = 3, SwayPhase = 0.7, SwayFreq = 1.1,
        };
        for (int i = 0; i < 180; i++)
            free.UpdateFalling(ref freeBoundary, 1.0 / 60, 800, 600);
        check(freeBoundary.State == FlakeState.Falling && freeBoundary.LandedOn == null
            && freeBoundary.Y < 590,
            "free drift ignores floor and taskbar supports, then keeps circulating inside the desktop");

        field._settings.Wind = 0;
        var support = new Surface { Handle = new IntPtr(601), Alive = true,
            Kind = SurfaceKind.Window, Left = 3500, Right = 4500, Top = 900, Bottom = 1800 };
        field._surfaces = new[] { support };
        field._obstacles = new[] { new WindowObstacle { Handle = support.Handle, Visible = true,
            Bounds = new Native.RECT { Left = 3500, Right = 4500, Top = 900, Bottom = 1800 } } };
        field._flakes = new[] { new Flake { State = FlakeState.Settling, LandedOn = support,
            X = 4000, Y = 898, OffsetX = 500, SettleLife = 60, SettleTime = 10, Size = 3, LooseSnow = true } };
        field.BuildSnowRidges();
        check(Math.Abs(support.RawSnowHeights[166] - 0.8) < 0.00001,
            "a deposited grain contributes 0.8px of raw height, still well below the old 2.4px");
        foreach (var kind in new[] { SurfaceKind.Window, SurfaceKind.Icon, SurfaceKind.ScreenBottom })
        {
            support.Kind = kind;
            field.BuildSnowRidges();
            check(Math.Abs(support.RawSnowHeights[166] - 0.8) < 0.00001,
                $"{kind} banks all use the same moderated deposition volume");
        }
        support.Kind = SurfaceKind.Window;
        field.ApplyClickBurst(4000, 850);
        check(field._flakes[0].Vy < 0 && field._flakes[0].ImpulseY < 0,
            "clicking above a bank ejects it outwards instead of forcing it into its owner");
        // This location exercises the owner's clipping rectangle directly.
        field._flakes[0].Y = 930;
        field.ApplyClickBurst(4000, 940);
        check(field._flakes[0].ReleasedFrom == support && field.IsFlakeVisible(in field._flakes[0])
            && field._flakes[0].SettleTime == 10 && field._flakes[0].SettleLife == 60,
            "a repeated burst retains foreground visibility and the grain's original melt age");

        field._obstacles = Array.Empty<WindowObstacle>();
        field._surfaces = Array.Empty<Surface>();
        field._flakes = Enumerable.Range(0, 180).Select(i => new Flake
        {
            State = FlakeState.Falling, X = 3950 + i % 30 * 3, Y = 700 + i / 30 * 3,
            Size = 2.5, SwayPhase = i * 0.1, SettleLife = i < 60 ? 60 : 0,
            SettleTime = i < 60 ? 10 : 0, LooseSnow = i < 60, ReleasedFrom = i < 60 ? support : null,
        }).ToArray();
        for (int click = 0; click < 5; click++)
        {
            double cx = field._flakes.Average(f => f.X), cy = field._flakes.Average(f => f.Y);
            field.ApplyClickBurst(cx, cy);
            for (int step = 0; step < 12; step++)
                foreach (ref var f in field._flakes.AsSpan())
                    field.UpdateFalling(ref f, 1.0 / 120, 8000, 2000);
        }
        check(field._flakes.All(f => f.State == FlakeState.Falling)
            && field._flakes.Take(60).All(f => f.ReleasedFrom == support),
            "five repeated bursts conserve all 180 in-bounds flakes and all released rendering planes");
        check(field._flakes.Skip(60).All(f => !f.LooseSnow && f.SettleLife == 0),
            "bursts preserve the atmospheric stream instead of converting fresh snow to disposable bank grains");

        support.Motion = new SurfaceMotion(3500, 900, 4500, 1800, 1200, 0, true, 1100, 0);
        var carried = new Flake { OffsetX = 300, SwayPhase = 1 };
        CarryMomentum(ref carried, support, 1.0 / 120);
        check(carried.Vx > 0 && carried.Vx < 130,
            "a window speed sample transfers momentum gradually instead of assigning the entire velocity");
        double velocity = carried.Vx;
        field.ReleaseForMotion(ref carried, support, true);
        check(carried.Vx > velocity && carried.Vx < 600 && carried.Vy > -40,
            "fast-drag release adds limited momentum and a small lift without a rigid high-speed launch");
    }
}
