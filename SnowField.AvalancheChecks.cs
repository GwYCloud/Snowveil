namespace ZenSnow;

internal sealed partial class SnowField
{
    private static void RunAvalancheChecks(Action<bool, string> check)
    {
        using var field = new SnowField(new SnowSettings { Wind = 0, SnowDepth = 14 }, IntPtr.Zero);
        field.SetBounds(900, 700, 0, 0);
        var bank = new Surface { Handle = new IntPtr(780), Left = 100, Right = 190, Top = 220,
            Bottom = 240, Alive = true, Kind = SurfaceKind.Icon };
        field._surfaces = new[] { bank };
        field._obstacles = Array.Empty<WindowObstacle>();
        // Four times as many grains maintain the same deliberately overloaded
        // fixture after reducing the deposited volume per grain to one quarter.
        field._flakes = Enumerable.Range(0, 1040).Select(i => new Flake
        {
            State = FlakeState.Settling, LandedOn = bank, OffsetX = 3 + i % 85,
            X = bank.Left + 3 + i % 85, Y = bank.Top - 2, Size = 2, BaseAlpha = 1,
            SettleLife = 60, SettleTime = 10, LooseSnow = true,
        }).ToArray();
        field.BuildSnowRidges();
        check(bank.SnowHeights[0] < 0.2 && bank.SnowHeights.Max() > 8
            && bank.SnowHeights[^2] < bank.SnowHeights.Max(),
            "an overloaded name bank tapers to open edges instead of a rectangular air wall");
        check(Enumerable.Range(1, bank.SnowHeights.Length - 1)
            .All(i => Math.Abs(bank.SnowHeights[i] - bank.SnowHeights[i - 1]) <= ReposeSlope * Surface.SnowStep + 0.001),
            "every rendered bank respects the stable slope across all cells");
        var centreGrain = field._flakes[42];
        centreGrain.OffsetX = 45; centreGrain.FlowVx = 0;
        var shoulderGrain = centreGrain;
        shoulderGrain.OffsetX = 3;
        field.AdvanceAvalanche(ref centreGrain, bank, 0.1);
        field.AdvanceAvalanche(ref shoulderGrain, bank, 0.1);
        check(Math.Abs(centreGrain.FlowVx) < 1
            && Math.Abs(shoulderGrain.FlowVx) > Math.Abs(centreGrain.FlowVx) * 4,
            "an overloaded centre creeps gently while open shoulders do most of the sliding");
        int total = field._flakes.Length;
        for (int step = 0; step < 240; step++)
        {
            foreach (ref var grain in field._flakes.AsSpan())
            {
                if (grain.State == FlakeState.Settling) field.UpdateSettling(ref grain, 1.0 / 120);
                else if (grain.State == FlakeState.Falling) field.UpdateFalling(ref grain, 1.0 / 120, 900, 700);
            }
            if (step % 2 == 0) field.BuildSnowRidges();
        }
        int spilled = field._flakes.Count(f => f.State == FlakeState.Falling);
        check(spilled > 8 && field._flakes.Count(f => f.State == FlakeState.Settling) > total * 0.5,
            "overloaded snow physically travels downhill and leaves both open edges");
        check(field._flakes.All(f => f.State is FlakeState.Falling or FlakeState.Settling)
            && field._flakes.All(f => Math.Abs(f.SettleTime - 12) < 0.00001),
            "avalanching conserves grains and their existing melt age instead of deleting surplus snow");
        check(field._flakes.Where(f => f.State == FlakeState.Falling).Any(f => f.X < bank.Left)
            && field._flakes.Where(f => f.State == FlakeState.Falling).Any(f => f.X > bank.Right),
            "free banks spill to the left and right without reflecting at label bounds");

        var neighbour = new Surface { Handle = new IntPtr(781), Left = 190, Right = 300, Top = 220,
            Bottom = 250, Alive = true, Kind = SurfaceKind.Window };
        field._surfaces = new[] { bank, neighbour };
        field.BuildSnowRidges();
        check(bank.RightNeighbour == neighbour && neighbour.LeftNeighbour == bank,
            "touching, exposed supports share a continuous ledge");
        var crossing = new Flake { State = FlakeState.Settling, LandedOn = bank,
            OffsetX = 89.9, FlowVx = 90, X = 189.9, Y = 218, SettleLife = 60, SettleTime = 12 };
        field.AdvanceAvalanche(ref crossing, bank, 0.02);
        check(crossing.LandedOn == neighbour && crossing.State == FlakeState.Settling && crossing.SettleTime == 12,
            "sliding snow transfers across touching supports without a wall or reset lifetime");

        foreach (bool loose in new[] { false, true })
        {
            Flake Flight() => new() { State = FlakeState.Falling, X = 450, Y = 100, Size = 3, LooseSnow = loose };
            field._surfaces = Array.Empty<Surface>();
            var right = Flight(); var left = Flight(); var calm = Flight();
            field._settings.Wind = 2; field._settings.WindDirection = 0;
            for (int i = 0; i < 120; i++) field.UpdateFalling(ref right, 1.0 / 120, 900, 700);
            field._settings.WindDirection = 180;
            for (int i = 0; i < 120; i++) field.UpdateFalling(ref left, 1.0 / 120, 900, 700);
            field._settings.Wind = 0;
            for (int i = 0; i < 120; i++) field.UpdateFalling(ref calm, 1.0 / 120, 900, 700);
            check(right.X > 470 && left.X < 430 && Math.Abs(calm.X - 450) < 8,
                $"{(loose ? "detached" : "fresh")} airborne snow follows the same horizontal wind direction and strength");
            var up = Flight(); var down = Flight();
            field._settings.Wind = 2; field._settings.WindDirection = 270;
            for (int i = 0; i < 60; i++) field.UpdateFalling(ref up, 1.0 / 120, 900, 700);
            field._settings.WindDirection = 90;
            for (int i = 0; i < 60; i++) field.UpdateFalling(ref down, 1.0 / 120, 900, 700);
            check(up.Y < down.Y - 10,
                $"{(loose ? "detached" : "fresh")} airborne snow also responds to the vertical wind component");
        }
        var thrown = new Flake { State = FlakeState.Falling, X = 400, Y = 100, Size = 3, LooseSnow = true, Vx = -650 };
        field._settings.WindDirection = 0;
        field.UpdateFalling(ref thrown, 1.0 / 120, 900, 700);
        check(thrown.Vx < -600, "changing the wind bends a thrown grain gradually without replacing its inertia");
        var saved = new SnowSettings { Wind = 2.7, WindDirection = 225 }.Clone();
        check(saved.Wind == 2.7 && saved.WindDirection == 225, "wind vector settings survive independent persistence");
        check(OverlayWindow.CoversFullscreen(new Rectangle(2, 2, 2556, 1596), new Rectangle(0, 0, 2560, 1600))
            && !OverlayWindow.CoversFullscreen(new Rectangle(0, 0, 2476, 1600), new Rectangle(0, 0, 2560, 1600))
            && OverlayWindow.CoversFullscreen(new Rectangle(-1920, -400, 1920, 1080), new Rectangle(-1920, -400, 1920, 1080)),
            "fullscreen hiding tolerates DWM rounding, preserves ordinary work-area windows and handles negative monitors");
    }
}
