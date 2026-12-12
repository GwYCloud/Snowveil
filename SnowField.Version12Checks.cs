namespace ZenSnow;

internal sealed partial class SnowField
{
    private static void RunVersion12Checks(Action<bool, string> check)
    {
        var settings = new SnowSettings
        {
            Density = 100, VariableSnowfall = true, SnowfallMinimum = 40, SnowfallMaximum = 200,
            SnowballPlay = true, SnowballMaxSize = 80, ArtworkResolution = 50,
        };
        using var field = new SnowField(settings, IntPtr.Zero);
        field.SetBounds(800, 600, 0, 0);
        field._surfaces = Array.Empty<Surface>();
        field._obstacles = Array.Empty<WindowObstacle>();
        int min = 1000, max = 0;
        for (int i = 0; i < 2000; i++)
        {
            field._time = i * 0.1;
            int amount = field.WeatherDensity();
            min = Math.Min(min, amount);
            max = Math.Max(max, amount);
        }
        check(min >= 40 && max <= 200 && max - min > 20,
            "variable snowfall moves within its selected bounds over time");
        var flake = new Flake { SwayPhase = 1.2, Rotation = 1, Spin = 0 };
        field.AdvanceRotation(ref flake, 1);
        check(Math.Abs(flake.Rotation - 1) > 0.1,
            "airborne hand-drawn shapes retain natural rotation without an impact");
        check(SegmentHitsRectangle(0, 150, 400, 150, new RectangleF(100, 100, 100, 100))
            && SegmentHitsRectangle(150, 0, 150, 400, new RectangleF(100, 100, 100, 100))
            && !SegmentHitsRectangle(0, 20, 400, 20, new RectangleF(100, 100, 100, 100)),
            "swept snowball collision covers vertical and horizontal window edges");
        var support = new Surface { Alive = true, Left = 100, Right = 700, Top = 400, Bottom = 500, Kind = SurfaceKind.Window };
        field._surfaces = new[] { support };
        field._flakes = Enumerable.Range(0, 300).Select(i => new Flake
        {
            State = FlakeState.Settling, LandedOn = support, OffsetX = 300,
            X = 400, Y = 398, BaseAlpha = 1, Size = 3, SettleLife = 60,
        }).ToArray();
        settings.SnowDepth = 60;
        field.BuildSnowRidges();
        check(support.SnowHeights.Max() > 20 && support.SnowHeights.Max() <= 60,
            "concentrated snowfall builds a deep mound inside the selected maximum height");
        field.ConsumeBankSnow(400, 400 - SnowContactDepth(support, 300));
        check(field._ballRadius > 6 && field._ballRadius <= settings.SnowballMaxSize / 2
            && field._flakes.Any(f => f.State == FlakeState.Inactive),
            "rolling a snowball consumes a bank and respects its adjustable maximum size");
        field._ballActive = true;
        field._ballX = 400; field._ballY = 350;
        field.BurstSnowball();
        check(!field._ballActive && field._flakes.Any(f => f.State == FlakeState.Falling && f.LooseSnow),
            "a burst turns consumed snow into airborne flakes eligible to settle again");
        var roundTrip = settings.Clone();
        check(roundTrip.VariableSnowfall && roundTrip.SnowballPlay && roundTrip.ArtworkResolution == 50
            && roundTrip.SnowballMaxSize == 80 && roundTrip.SnowfallMaximum == 200,
            "new snowfall, snowball and rendering controls survive persistence");
    }
}
