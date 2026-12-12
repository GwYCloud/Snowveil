namespace ZenSnow;

internal sealed partial class SnowField
{
    private static void RunFeatureChecks(Action<bool, string> check)
    {
        using var field = new SnowField(new SnowSettings(), IntPtr.Zero);
        field.SetBounds(800, 600, 0, 0);
        var support = new Surface { Left = 0, Right = 800, Top = 300, Alive = true };
        field._surfaces = new[] { support };
        field._obstacles = Array.Empty<WindowObstacle>();
        field._flakes = new[]
        {
            new Flake { X = 90, Y = 100, State = FlakeState.Falling, Size = 3 },
            new Flake { X = 110, Y = 100, State = FlakeState.Falling, Size = 3 },
            new Flake { X = 400, Y = 100, State = FlakeState.Falling, Size = 3 },
            new Flake { X = 100, Y = 110, State = FlakeState.Settling,
                LandedOn = support, OffsetX = 100, Size = 3, SettleLife = 60 },
        };
        field.ReadMouseState(100, 100, false, 0.02);
        field.PrepareMouseWind();
        check(field._flakes.All(f => f.Vx == 0), "disabled mouse interactions have no physical effect");
        field.ApplyClickBurst(100, 120);
        check(field._flakes[3].State == FlakeState.Falling && field._flakes[3].LandedOn == null
            && field._flakes[3].Vy < 0, "a burst releases nearby ridge grains with an upward impulse");
        check(field._flakes[2].Vx == 0, "click bursts stay local");
        field._settings = new SnowSettings { ClickBurst = true };
        field.ResetMouseWind();
        field._flakes[0].X = 90; field._flakes[0].Y = 100; field._flakes[0].Vx = 0;
        field.ReadMouseState(100, 100, true, 0.02);
        check(field._flakes[0].Vx == 0, "enabling click interaction while held cannot create a false click");
        field.ReadMouseState(100, 100, false, 0.02);
        field.ReadMouseState(100, 100, true, 0.02);
        double impulse = field._flakes[0].Vx;
        field.ReadMouseState(300, 100, true, 0.02);
        check(impulse < 0 && field._flakes[0].Vx == impulse, "holding the button produces exactly one burst");

        field._flakes = new[]
        {
            new Flake { State = FlakeState.Settling, LandedOn = support,
                OffsetX = 300, Size = 3, SettleLife = 60, SettleTime = 0 },
        };
        field.BuildSnowRidges();
        float single = support.SnowHeights[100];
        field._flakes = Enumerable.Repeat(field._flakes[0], 50).ToArray();
        field.BuildSnowRidges();
        float thick = support.SnowHeights[100];
        check(thick > single * 3 && thick <= field.Settings.SnowDepth,
            "local accumulation gains real height while respecting the selected depth cap");
        field._settings.SnowDepth = 6;
        field.BuildSnowRidges();
        check(support.SnowHeights.Max() <= 6, "thin snow setting caps a dense ridge immediately");
        field._settings.SnowDepth = 24;
        field.BuildSnowRidges();
        check(support.SnowHeights.Max() > 6 && support.SnowHeights.Max() <= 24,
            "a thicker setting permits a deeper bank while its free slopes remain stable");
        double top = support.Top - support.SnowHeights[100];
        check(field.FindSurface(300, 300, top - 1, top + 1) == support,
            "falling grains collide with the accumulated height instead of entering the bank");
        field._settings.FlakeSize *= 2;
        field._settings.MeltSeconds = 15;
        field.ApplyParticleSettings();
        check(field._flakes[0].Size == 6 && field._flakes[0].SettleLife == 15
            && field._flakes[0].LandedOn == support, "size and melt controls apply without deleting attached snow");

        byte[] grain = OverlayWindow.MakeSprite(14, 0);
        byte[] hex = OverlayWindow.MakeSprite(14, 1);
        byte[] chip = OverlayWindow.MakeSprite(14, 2);
        check(!grain.SequenceEqual(hex) && !hex.SequenceEqual(chip),
            "grain, hexagon and broken-crystal sprites have distinct silhouettes");
        check(grain[7 * 14 + 7] == 255 && hex[7 * 14 + 7] == 255 && chip[7 * 14 + 7] == 255,
            "all shapes retain solid opaque cores");
        check(Enumerable.Range(0, 100).Select(i => OverlayWindow.SpriteFamily(SnowStyle.Mixed, i / 15.0))
            .Distinct().Count() == 3, "mixed mode selects all three fixed sprite families");
        var saved = new SnowSettings { Style = SnowStyle.Mixed, SnowDepth = 24, ClickBurst = true, MouseInteraction = true }.Clone();
        check(saved.Style == SnowStyle.Mixed && saved.SnowDepth == 24 && saved.ClickBurst && saved.MouseInteraction,
            "new visual and interaction settings survive JSON round-trip");
        var legacy = System.Text.Json.JsonSerializer.Deserialize<SnowSettings>("{}")!;
        check(legacy.Style == SnowStyle.Grain && legacy.SnowDepth == 14 && !legacy.ClickBurst && !legacy.MouseInteraction,
            "old configurations receive safe defaults for new controls");

        var layout = new DesktopLayout(new Rectangle(-1920, -400, 4480, 2000), new[]
        {
            new Rectangle(-1920, -400, 1920, 1080), new Rectangle(0, 0, 2560, 1600),
        });
        check(layout.Displays[0] == new Rectangle(0, 0, 1920, 1080)
            && layout.Displays[1] == new Rectangle(1920, 400, 2560, 1600),
            "negative monitor origins convert to consistent local physical pixels");
        check(!layout.Contains(500, 1500) && layout.Contains(2500, 1500),
            "an L-shaped desktop does not turn its gap into a screen");
        check(layout.SpawnDisplay(0).Width == 1920 && layout.SpawnDisplay(0.999).Width == 2560,
            "snow can spawn above each physical monitor");
        field.SetBounds(4480, 2000, -1920, -400, new[]
        {
            new Rectangle(-1920, -400, 1920, 1080), new Rectangle(0, 0, 2560, 1600),
        });
        var surfaces = new List<Surface>();
        field.CollectWindowSurfaces(surfaces, new HashSet<IntPtr>());
        check(surfaces.Count(s => s.Kind == SurfaceKind.ScreenBottom) == 2
            && surfaces.Where(s => s.Kind == SurfaceKind.ScreenBottom).Select(s => s.Top).Distinct().Count() == 2,
            "unequal monitor bottoms receive separate collision surfaces");
        check(DesktopLayout.CoversDisplay(new Rectangle(-1920, -400, 1920, 1080),
            new Rectangle(-1920, -400, 1920, 1080)), "fullscreen detection handles a secondary monitor with negative origin");
        check(!DesktopLayout.CoversDisplay(new Rectangle(0, 0, 2560, 1552), new Rectangle(0, 0, 2560, 1600)),
            "a maximized window that leaves a taskbar is not fullscreen");
        field.SetBounds(1920, 1080, 0, 0);
        check(field._flakes.Count(f => f.State == FlakeState.Falling) == field.Settings.Density && field._surfaces.Length == 0
            && field._layout.Displays.Length == 1, "desktop rebuild discards stale coordinates and retains settings");
        field._settings.Density = 20;
        field._flakes = Enumerable.Repeat(new Flake { State = FlakeState.Inactive }, 100).ToArray();
        for (int i = 0; i < 20; i++)
            field._flakes[i] = new Flake { State = FlakeState.Settling, LandedOn = support, SettleLife = 60 };
        field._emissionCredit = 0;
        for (int i = 0; i < 10; i++) field.EmitFreshSnow(0.1);
        check(field._flakes.Any(f => f.State == FlakeState.Falling)
            && field._flakes.Count(f => f.State == FlakeState.Settling) == 20,
            "fresh snow keeps spawning even when every original grain has settled");
    }

    internal static void RunSimulationCheck()
    {
        // Accelerated simulation is deliberately separate from real hours of GPU/GDI uptime.
        using var field = new SnowField(new SnowSettings { Density = 700, MouseInteraction = false }, IntPtr.Zero);
        field.SetBounds(2560, 1600, 0, 0);
        var floor = new Surface { Left = 0, Right = 2560, Top = 1599, Alive = true, Kind = SurfaceKind.ScreenBottom };
        field._surfaces = new[] { floor };
        const int frames = 216000; // two simulated hours at 30fps
        for (int frame = 0; frame < frames; frame++)
        {
            field.AdvanceFlakes(1.0 / 30);
            if (frame % 9000 == 0)
            {
                if (field._flakes.Any(f => !double.IsFinite(f.X) || !double.IsFinite(f.Y)))
                    throw new InvalidOperationException("Non-finite particle in accelerated simulation.");
            }
        }
        if (field._flakes.Length != ParticleCapacity(700, 60) || floor.SnowHeights.Length > 860)
            throw new InvalidOperationException("Particle or ridge storage grew unexpectedly.");
        Log.Info($"SIMULATION PASS: frames={frames}; simulatedHours=2; particles={field._flakes.Length}; ridgeCells={floor.SnowHeights.Length}; actualHoursNotTested=true");
    }
}
