namespace ZenSnow;

internal sealed partial class SnowField
{
    private static void RunWindowPhysicsChecks(Action<bool, string> check)
    {
        using var field = new SnowField(new SnowSettings { Wind = 0, Speed = 4 }, IntPtr.Zero);
        field.SetBounds(1200, 900, 0, 0);
        Surface Window(int id, int left, int top, int width = 400, int height = 250) => new()
        {
            Handle = new IntPtr(id), Left = left, Right = left + width,
            Top = top, Bottom = top + height, Alive = true, Kind = SurfaceKind.Window,
        };
        Flake Grain(Surface s, double x) => new()
        {
            X = x, Y = s.Top - 2, OffsetX = x - s.Left, OffsetY = -2,
            State = FlakeState.Settling, LandedOn = s, SettleLife = 60,
            SettleTime = 10, Size = 3, BaseAlpha = 1, LooseSnow = true,
        };
        void Scene(params Surface[] surfaces)
        {
            field._surfaces = surfaces;
            field._obstacles = Array.Empty<WindowObstacle>();
            field._seen.Clear();
            field._obstacleSeen.Clear();
            field.SyncSurfaces(0.02);
        }
        void Move(Surface s, int dx, int dy)
        {
            s.Left += dx; s.Right += dx;
            s.Top += dy; s.Bottom += dy;
        }

        var source = Window(10, 100, 200);
        Scene(source);
        var snow = new Flake { X = 300, Y = 194, Vy = 200, Size = 3, State = FlakeState.Falling };
        field.UpdateFalling(ref snow, 0.04, 1200, 900);
        check(snow.State == FlakeState.Settling && snow.LandedOn == source && snow.Vy == 0,
            "a falling grain is captured and its downward velocity is removed");
        double landedX = snow.X, landedY = snow.Y;
        for (int i = 0; i < 400; i++) field.UpdateSettling(ref snow, 0.02);
        check(snow.State == FlakeState.Settling && snow.X == landedX && snow.Y == landedY
            && snow.Vx == 0 && snow.Vy == 0,
            "captured snow remains at rest for eight simulated seconds without sinking");
        snow.SettleTime = 59.99;
        field.UpdateSettling(ref snow, 0.02);
        check(snow.State == FlakeState.Inactive, "stationary captured snow still melts at its configured lifetime");

        snow = Grain(source, 300);
        for (int i = 0; i < 30; i++)
        {
            Move(source, 5, 0); field.SyncSurfaces(1.0 / 30);
            field.UpdateSettling(ref snow, 1.0 / 30);
        }
        check(snow.State == FlakeState.Settling && Math.Abs(snow.X - 450) < 0.001,
            "ordinary slow horizontal dragging carries snow without changing its local position");

        source = Window(11, 100, 160);
        var target = Window(12, 180, 260);
        Scene(source, target);
        snow = Grain(source, 300);
        for (int i = 0; i < 14; i++)
        {
            Move(source, 0, 10); field.SyncSurfaces(0.1);
            field.UpdateSettling(ref snow, 0.1);
        }
        check(snow.State == FlakeState.Settling && snow.LandedOn == target && snow.Y == 258,
            "snow on a slowly lowered upper window transfers onto the lower window");
        check(Math.Abs(snow.SettleTime - 11.4) < 0.001 && snow.SettleLife == 60,
            "transferring between windows preserves the original remaining melt lifetime");
        Move(source, 0, 30); field.SyncSurfaces(0.1);
        field.UpdateSettling(ref snow, 0.1);
        check(snow.LandedOn == target && snow.Y == 258,
            "transferred snow stays on its new support when the old window continues downward");

        source = Window(13, 100, 160, 500);
        target = Window(14, 180, 260, 100);
        var farther = Window(15, 100, 320, 500);
        Scene(source, farther, target);
        snow = Grain(source, 240);
        // A long frame at a moderate measured speed crosses two tops. The first
        // physical contact must win, independently of collection order.
        Move(source, 0, 180); field.SyncSurfaces(0.25);
        field.UpdateSettling(ref snow, 0.25);
        check(snow.LandedOn == target, "a downward sweep chooses the first crossed top, not list order");

        source = Window(16, 100, 160);
        target = Window(17, 700, 260);
        Scene(source, target);
        snow = Grain(source, 300);
        Move(source, 0, 110); field.SyncSurfaces(0.2);
        field.UpdateSettling(ref snow, 0.2);
        check(snow.LandedOn == source, "a window outside the grain's impact position cannot catch carried snow");

        source = Window(18, 100, 200);
        target = Window(19, 100, 330);
        Scene(source, target);
        snow = Grain(source, 300);
        Move(target, 0, -140); field.SyncSurfaces(0.25);
        field.UpdateSettling(ref snow, 0.1);
        check(snow.LandedOn == target && snow.Y == 188,
            "the existing upward lift still transfers snow onto the rising top");
        check(snow.SettleTime > 10 && snow.SettleTime < 10.11,
            "lifting snow does not grant it a fresh melt lifetime");

        source = Window(20, 100, 300);
        var sweeper = Window(21, 50, 100, 100, 250);
        Scene(sweeper, source);
        snow = Grain(source, 300);
        Move(sweeper, 550, 0); field.SyncSurfaces(0.1);
        field.UpdateSettling(ref snow, 0.1);
        check(snow.State == FlakeState.Falling && snow.LandedOn == null && snow.X > sweeper.Right && snow.Vx > 0,
            "a rightward window side sweeps snow beyond its final edge even when it crosses a whole bank in one frame");
        check(snow.ReleasedFrom == source && snow.ReleaseCooldown > 0,
            "swept snow cannot instantly glue itself back onto the bank it just left");

        sweeper = Window(22, 650, 100, 100, 250);
        Scene(sweeper, source);
        snow = Grain(source, 300);
        Move(sweeper, -620, 0); field.SyncSurfaces(0.1);
        field.UpdateSettling(ref snow, 0.1);
        check(snow.State == FlakeState.Falling && snow.X < sweeper.Left && snow.Vx < 0,
            "leftward side sweeps work symmetrically");

        sweeper = Window(23, 50, 100, 100, 150);
        Scene(sweeper, source);
        snow = Grain(source, 300);
        Move(sweeper, 550, 0); field.SyncSurfaces(0.1);
        field.UpdateSettling(ref snow, 0.1);
        check(snow.State == FlakeState.Settling && snow.LandedOn == source,
            "a short window whose side never reaches the bank cannot sweep it");

        sweeper = Window(24, 50, 100, 100, 250);
        Scene(sweeper, source);
        field._obstacles = new[]
        {
            new WindowObstacle { Handle = new IntPtr(999), Visible = true,
                Bounds = new Native.RECT { Left = 0, Right = 1200, Top = 0, Bottom = 900 } },
            new WindowObstacle { Handle = sweeper.Handle, Visible = true,
                Bounds = new Native.RECT { Left = 600, Right = 700, Top = 100, Bottom = 350 } },
        };
        snow = Grain(source, 300);
        Move(sweeper, 550, 0); field.SyncSurfaces(0.1);
        field.UpdateSettling(ref snow, 0.1);
        check(snow.LandedOn == source, "a side hidden behind a higher opaque window cannot sweep visible snow through it");

        source = Window(25, 200, 300);
        sweeper = Window(26, 50, 100, 100, 250);
        Scene(sweeper, source);
        snow = Grain(source, 300);
        Move(source, 40, 0); Move(sweeper, 40, 0);
        field.SyncSurfaces(0.1); field.UpdateSettling(ref snow, 0.1);
        check(snow.LandedOn == source && snow.X == 340,
            "windows moving together do not invent a relative side collision");

        source = Window(27, 100, 200);
        Scene(source);
        snow = Grain(source, 300);
        for (int i = 0; i < 6 && snow.State == FlakeState.Settling; i++)
        {
            Move(source, 70, 0); field.SyncSurfaces(1.0 / 30);
            field.UpdateSettling(ref snow, 1.0 / 30);
        }
        check(snow.State == FlakeState.Falling && snow.LandedOn == null && snow.X < source.Left + 190,
            "sustained fast dragging peels snow away without teleporting it with the bank");
        double releaseY = snow.Y, upwardVelocity = snow.Vy;
        Move(source, 600, 0); field.SyncSurfaces(0.02);
        for (int i = 0; i < 50; i++) field.UpdateFalling(ref snow, 0.02, 1200, 900);
        check(snow.State == FlakeState.Falling && snow.Y > releaseY && snow.Vy > upwardVelocity,
            "a released grain follows an arc, decelerates in air and eventually falls under gravity");

        source = Window(28, 100, 200);
        Scene(source);
        snow = Grain(source, 300);
        Move(source, 6, 0); field.SyncSurfaces(0.02); field.UpdateSettling(ref snow, 0.02);
        double priorVelocity = snow.Vx, priorX = snow.X;
        Move(source, 60, 0); field.SyncSurfaces(0.02); field.UpdateSettling(ref snow, 0.02);
        check(snow.State == FlakeState.Falling && snow.Vx >= priorVelocity * 0.6
            && snow.Vx < 1800 && snow.X < priorX + 30,
            "detachment blends limited carrier momentum without inheriting the entire instantaneous jump");

        source = Window(29, 100, 200);
        Scene(source);
        snow = Grain(source, 300);
        Move(source, 0, 80); field.SyncSurfaces(0.02); field.UpdateSettling(ref snow, 0.02);
        check(snow.State == FlakeState.Falling && snow.Y < 230 && snow.Vy > 0,
            "a fast downward drag releases snow into continuous flight instead of pulling it to the final window pose");

        source = Window(33, 100, 200);
        target = Window(34, 100, 380);
        Scene(source, target);
        snow = Grain(source, 300);
        Move(source, 0, 250); field.SyncSurfaces(0.02); field.UpdateSettling(ref snow, 0.02);
        for (int i = 0; i < 100 && snow.State == FlakeState.Falling; i++)
        {
            field.SyncSurfaces(0.02);
            field.UpdateFalling(ref snow, 0.02, 1200, 900);
        }
        check(snow.State == FlakeState.Settling && snow.LandedOn == target && snow.Vy == 0,
            "inertially released snow falls under gravity and is caught by a different lower window");
        double caughtY = snow.Y;
        field.SyncSurfaces(0.02); field.UpdateSettling(ref snow, 0.02);
        check(snow.LandedOn == target && snow.Y == caughtY,
            "recaptured loose snow stays on the new support instead of continuing downward");

        field._flakes = new[] { Grain(target, 300) };
        field.ApplyClickBurst(300, target.Top + 10);
        check(field._flakes[0].SettleTime == 10 && field._flakes[0].SettleLife == 60
            && field._flakes[0].ReleasedFrom == target,
            "click impulses preserve a bank grain's remaining lifetime and release its old support");

        foreach (double dt in new[] { 1.0 / 30, 1.0 / 50, 1.0 / 60 })
        {
            source = Window(30, 100, 200);
            Scene(source);
            snow = Grain(source, 300);
            int distance = (int)Math.Round(1800 * dt);
            for (int i = 0; i < Math.Ceiling(0.2 / dt) && snow.State == FlakeState.Settling; i++)
            {
                Move(source, distance, 0); field.SyncSurfaces(dt); field.UpdateSettling(ref snow, dt);
            }
            check(snow.State == FlakeState.Falling, $"fast-drag inertia is measured per second at {1 / dt:F0} fps");
        }

        source = Window(31, 100, 200);
        Scene(source);
        snow = Grain(source, 300);
        field._seen.Clear(); Move(source, 500, 0);
        field.SyncSurfaces(0.02); field.UpdateSettling(ref snow, 0.02);
        check(snow.State == FlakeState.Settling && snow.X == 800,
            "a newly observed window has no invented pre-spawn velocity");
        source.Right = source.Left + 10;
        field.SyncSurfaces(0.02); field.UpdateSettling(ref snow, 0.02);
        check(snow.State == FlakeState.Falling, "narrowing a window releases grains beyond the new supporting span");

        target = Window(32, 100, 200, 30);
        Scene(target);
        check(field.FindSurface(0, 300, 170, 230) == null,
            "a diagonal path passing the window before reaching its top cannot produce a false catch");
        target.SnowHeights = Enumerable.Repeat(14f, 20).ToArray();
        snow = new Flake { X = 120, Y = 190, Vy = 20, Size = 3, State = FlakeState.Falling };
        field.UpdateFalling(ref snow, 0.02, 1200, 900);
        check(snow.LandedOn == target && snow.Y == 186,
            "a growing snow bank resolves shallow overlap without letting fresh snow sink through");
        snow = new Flake { X = 120, Y = 210, Vy = 20, Size = 3, State = FlakeState.Falling };
        field.UpdateFalling(ref snow, 0.02, 1200, 900);
        check(snow.State == FlakeState.Falling,
            "snow already below a solid top is never teleported upward onto the window");
    }
}
