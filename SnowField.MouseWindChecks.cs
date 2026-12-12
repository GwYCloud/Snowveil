namespace ZenSnow;

internal sealed partial class SnowField
{
    private static void RunMouseWindChecks(Action<bool, string> check)
    {
        using var field = new SnowField(new SnowSettings
        {
            MouseInteraction = true, ClickBurst = false, Wind = 0, Density = 20,
        }, IntPtr.Zero);
        field.SetBounds(2400, 1600, 0, 0);
        field._surfaces = Array.Empty<Surface>();
        field._obstacles = Array.Empty<WindowObstacle>();
        Flake Air(double x = 700, double y = 400) => new()
        {
            X = x, Y = y, State = FlakeState.Falling, Size = 3, Vy = 80, SwayPhase = 1.1,
        };
        (double X, double Y) Swipe(double x0, double y0, double x1, double y1, double dt = 0.05)
        {
            field.ResetMouseWind();
            field.ReadMouseState(x0, y0, false, dt);
            field.ReadMouseState(x1, y1, false, dt);
            field.PrepareMouseWind();
            var sample = Air();
            return field.MouseWindAt(in sample);
        }
        field.ReadMouseState(700, 400, false, 0.02);
        field.PrepareMouseWind();
        var air = Air();
        check(field._mouseWakes.Count == 0 && field.MouseWindAt(in air).X == 0,
            "first pointer observation produces no invented wind or click");
        var right = Swipe(500, 400, 900, 400);
        var left = Swipe(900, 400, 500, 400);
        var down = Swipe(700, 200, 700, 600);
        var up = Swipe(700, 600, 700, 200);
        check(right.X > 100 && left.X < -100 && down.Y > 100 && up.Y < -100,
            "mouse wind follows right, left, down and up gestures without a button press");
        Swipe(500, 400, 900, 400);
        air = Air();
        var far = Air(700, 700);
        check(field.MouseWindAt(in air).X > 100 && field.MouseWindAt(in far) == (0, 0),
            "a fast sweep affects its whole path between samples but leaves distant snow alone");
        field.UpdateFalling(ref air, 0.05, 2400, 1600);
        check(air.Vx > 8 && !air.LooseSnow && air.SettleLife == 0,
            "airborne snow bends under mouse wind while keeping its atmospheric identity");
        // Check actual travel, not just the sign of the sampled wind vector.
        // Gravity must be overcome by an upward sweep; diagonals retain both axes.
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1),
            (1, 1), (-1, 1), (1, -1), (-1, -1) })
        {
            double length = Math.Sqrt(dx * dx + dy * dy);
            double ux = dx / length, uy = dy / length;
            var local = Swipe(700 - ux * 200, 400 - uy * 200, 700 + ux * 200, 400 + uy * 200);
            var moved = Air();
            field.UpdateFalling(ref moved, .12, 2400, 1600);
            check((dx == 0 || (moved.X - 700) * dx > 3)
                && (dy <= 0 || moved.Vy > 100)
                && (dy >= 0 || moved.Vy < -20),
                $"mouse sweep ({dx},{dy}) changes particle travel including lift against gravity: v={moved.Vx:F1},{moved.Vy:F1}");
            if (dx == 1 && dy == 0)
            {
                double oldVelocity = 0;
                double oldTravel = DampedAxis(ref oldVelocity, local.X * 2.2, 2.2, .12);
                check(moved.X - 700 > oldTravel * 2,
                    "airborne mouse wind causes over twice the previous horizontal displacement for the same sweep");
            }
        }
        // Equivalent elapsed time at different integrator rates keeps the gesture smooth.
        var paths = new List<(double X, double Y)>();
        foreach (int fps in new[] { 30, 60, 120 })
        {
            Swipe(840, 540, 560, 260);
            var moved = Air();
            double start = field._time;
            for (int i = 0; i < fps / 2; i++)
            {
                field._time = start + (i + .5) / fps;
                field.PrepareMouseWind();
                field.UpdateFalling(ref moved, 1.0 / fps, 2400, 1600);
            }
            paths.Add((moved.X, moved.Y));
        }
        check(paths.Max(p => p.X) - paths.Min(p => p.X) < 5
            && paths.Max(p => p.Y) - paths.Min(p => p.Y) < 5,
            "diagonal mouse gust travel remains within five pixels across 30, 60 and 120fps");
        Swipe(700, 600, 700, 200);
        var lifted = Air();
        field.UpdateFalling(ref lifted, .12, 2400, 1600);
        field._time += 1;
        field.PrepareMouseWind();
        for (int i = 0; i < 180; i++) field.UpdateFalling(ref lifted, 1.0 / 60, 2400, 1600);
        check(lifted.Vy > 0 && lifted.State == FlakeState.Falling && !lifted.LooseSnow,
            "lifted atmospheric snow falls again under gravity after the mouse wake expires");
        var slow = Swipe(690, 400, 710, 400, 0.2);
        var fast = Swipe(690, 400, 710, 400, 0.02);
        check(fast.X > slow.X * 1.5 && slow.X > 0,
            "the same brush at higher pointer speed produces stronger local wind");
        air = Air();
        double initial = field.MouseWindAt(in air).X;
        field._time += 0.3; field.PrepareMouseWind();
        double residual = field.MouseWindAt(in air).X;
        field._time += 0.6; field.PrepareMouseWind();
        check(residual > 0 && residual < initial * 0.5 && field.MouseWindAt(in air) == (0, 0),
            "a gesture leaves a fading wake and fully expires after the mouse stops");
        field.ResetMouseWind();
        for (int i = 0; i < 100; i++) field.ReadMouseState(700, 400, false, 0.02);
        check(field._mouseWakes.Count == 0, "a stationary pointer does not continuously blow snow away");
        Swipe(0, 400, 1800, 400, 0.02);
        check(field._mouseWakes.Count == 0, "pointer warps are not interpreted as screen-wide gusts");
        Swipe(500, 400, 900, 400, 0.3);
        check(field._mouseWakes.Count == 0, "a long pause resets gesture continuity");
        for (int i = 0; i < 1000; i++)
            field.ReadMouseState(600 + i % 2 * 100, 400, false, 0.01);
        field.PrepareMouseWind();
        air = Air();
        var crowded = field.MouseWindAt(in air);
        check(field._mouseWakes.Count <= 96 && Math.Abs(crowded.X) < 470 && Math.Abs(crowded.Y) < 100,
            "rapid gestures use bounded trail storage and cannot accumulate unlimited wind");
        field._settings.MouseInteraction = false;
        field.PrepareMouseWind();
        check(field._mouseWakes.Count == 0 && field.MouseWindAt(in air) == (0, 0),
            "disabling mouse wind clears the trail immediately");
        field._settings.MouseInteraction = true;

        var bank = new Surface { Handle = new IntPtr(6601), Alive = true, Kind = SurfaceKind.Window,
            Left = 100, Right = 1500, Top = 700, Bottom = 1300 };
        field._surfaces = new[] { bank };
        void Seed()
        {
            field.ResetMouseWind();
            field._seen.Clear();
            field.SyncSurfaces(0.02);
            field._flakes = Enumerable.Range(0, 180).Select(i => new Flake
            {
                X = 500 + i * 2, Y = 698, OffsetX = 400 + i * 2, State = FlakeState.Settling,
                LandedOn = bank, LooseSnow = true, Size = 3, SettleLife = 60, SettleTime = 10,
                SwayPhase = i * 0.73,
            }).ToArray();
            field.BuildSnowRidges();
        }
        void Gesture(double speed, int fps)
        {
            double dt = 1.0 / fps;
            int frames = (int)Math.Ceiling(800 / speed / dt);
            for (int frame = 0; frame <= frames; frame++)
            {
                field.ReadMouseState(300 + Math.Min(800, frame * speed * dt), 695, false, dt);
                for (int sub = 0; sub < 4; sub++)
                {
                    field._time += dt / 4;
                    field.PrepareMouseWind();
                    foreach (ref var flake in field._flakes.AsSpan())
                    {
                        if (flake.State == FlakeState.Settling) field.UpdateSettling(ref flake, dt / 4);
                        else field.UpdateFalling(ref flake, dt / 4, 2400, 1600);
                    }
                }
                field.BuildSnowRidges();
            }
        }
        Seed();
        Gesture(120, 60);
        check(field._flakes.All(f => f.State == FlakeState.Settling)
            && field._flakes.Average(f => f.OffsetX) > 579.1,
            "a gentle brush slides a bank along its ledge without instantly blasting it off");
        var releasedCounts = new List<int>();
        foreach (int fps in new[] { 30, 60, 120 })
        {
            Seed();
            Gesture(1600, fps);
            int released = field._flakes.Count(f => f.State == FlakeState.Falling);
            releasedCounts.Add(released);
            check(released > 5 && released < 180 && field._flakes.All(f => f.State != FlakeState.Inactive)
                && field._flakes.Where(f => f.State == FlakeState.Falling).All(f =>
                    f.ReleasedFrom == bank && f.SettleTime > 10 && f.SettleTime < 11),
                $"a fast {fps}fps brush peels partial snow without deleting grains or resetting age: released={released}/180");
        }
        check(releasedCounts.Max() - releasedCounts.Min() < 45,
            "brush peeling remains comparable across 30, 60 and 120fps pointer samples");
        Seed();
        field._obstacles = new[] { new WindowObstacle { Handle = new IntPtr(6602), Visible = true,
            Bounds = new Native.RECT { Left = 0, Right = 2000, Top = 500, Bottom = 1400 } } };
        Gesture(1600, 60);
        check(field._flakes.All(f => f.State == FlakeState.Settling && f.MouseStress == 0 && f.FlowVx == 0),
            "a foreground window shields hidden banks from mouse gestures");
        field._obstacles = Array.Empty<WindowObstacle>();
        foreach (var kind in new[] { SurfaceKind.Icon, SurfaceKind.ScreenBottom })
        {
            bank.Kind = kind;
            Seed(); Gesture(1600, 60);
            check(field._flakes.Any(f => f.State == FlakeState.Falling),
                $"mouse wind also lifts settled {kind} snow");
        }
        field.SetBounds(2400, 1600, 0, 0);
        check(field._mouseWakes.Count == 0 && !field._mouseSampled,
            "desktop geometry rebuild discards old mouse positions and wind trails");
    }
}
