namespace ZenSnow;

internal sealed partial class SnowField
{
    /// <summary>Deterministic checks against the actual physics and clipping methods.</summary>
    internal static int RunRegressionChecks()
    {
        int passed = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("FAIL: " + name);
            Log.Info("CHECK PASS: " + name);
            passed++;
        }

        using var field = new SnowField(new SnowSettings(), IntPtr.Zero);
        field.SetBounds(2560, 1600, 0, 0);
        var support = new Surface
        {
            Handle = new IntPtr(100), Left = 900, Right = 1500, Top = 300,
            Alive = true, Kind = SurfaceKind.Window,
        };
        var flake = new Flake
        {
            X = 150, Y = 200, OffsetX = 50, OffsetY = -4,
            State = FlakeState.Settling, LandedOn = support,
            SettleLife = 60, BaseAlpha = 1, SpriteIndex = 1,
        };
        field.UpdateSettling(ref flake, 0.02);
        Check(flake.State == FlakeState.Settling && flake.X == 950 && flake.Y == 298,
            "attached snow uses an exact local offset on a stationary support");

        support.Right = support.Left + 20;
        field.UpdateSettling(ref flake, 0.02);
        Check(flake.State == FlakeState.Falling, "resize immediately releases grains outside the new width");

        support.Left = 100; support.Right = 400; support.Top = 300;
        field._surfaces = new[] { support };
        field._obstacles = new[]
        {
            new WindowObstacle { Handle = new IntPtr(200), Visible = true,
                Bounds = new Native.RECT { Left = 200, Right = 450, Top = 200, Bottom = 400 } },
            new WindowObstacle { Handle = support.Handle, Visible = true,
                Bounds = new Native.RECT { Left = 100, Right = 400, Top = 300, Bottom = 600 } },
        };
        Check(field.FindSurface(150, 150, 295, 305) == support,
            "exposed part of a partially covered top edge catches snow");
        Check(field.FindSurface(250, 250, 295, 305) == null,
            "covered part of the same top edge rejects snow");

        field._obstacles[0].Bounds = new Native.RECT { Left = 0, Right = 2560, Top = 0, Bottom = 1600 };
        Check(field.FindSurface(150, 150, 295, 305) == null,
            "a maximized upper window still occludes lower surfaces");

        field._obstacles = new[]
        {
            new WindowObstacle { Handle = new IntPtr(200), Visible = true,
                Bounds = new Native.RECT { Left = 4, Right = 10, Top = 0, Bottom = 10 } },
        };
        Span<RectangleF> pieces = stackalloc RectangleF[64];
        int count = field.GetVisiblePieces(new RectangleF(0, 0, 10, 10), pieces);
        float area = 0;
        for (int i = 0; i < count; i++) area += pieces[i].Width * pieces[i].Height;
        Check(Math.Abs(area - 40) < 0.001,
            "sprites crossing a window boundary are clipped by pixel region");
        field._obstacles = new[]
        {
            new WindowObstacle { Handle = new IntPtr(201), IsTaskbar = true, Visible = true,
                Bounds = new Native.RECT { Left = 4, Right = 10, Top = 0, Bottom = 10 } },
        };
        count = field.GetVisiblePieces(new RectangleF(0, 0, 10, 10), pieces);
        Check(count == 1 && pieces[0].Width == 10,
            "taskbar geometry remains a snow support without clipping airborne snow above it");

        field._obstacles = new[]
        {
            new WindowObstacle { Handle = support.Handle, Visible = true,
                Bounds = new Native.RECT { Left = 100, Right = 400, Top = 300, Bottom = 600 } },
            new WindowObstacle { Handle = new IntPtr(300), Visible = true,
                Bounds = new Native.RECT { Left = 0, Right = 2560, Top = 0, Bottom = 1600 } },
        };
        count = field.GetVisiblePieces(new RectangleF(150, 290, 10, 9), pieces, support);
        Check(count == 1, "a lower window cannot erase snow on a higher window");

        field._flakes = new[]
        {
            new Flake { State = FlakeState.Settling, LandedOn = support, OffsetX = 50,
                BaseAlpha = 1, SettleLife = 60, SettleTime = 0 },
            new Flake { State = FlakeState.Settling, LandedOn = support, OffsetX = 65,
                BaseAlpha = 1, SettleLife = 60, SettleTime = 0 },
        };
        field.BuildSnowRidges();
        bool joined = true;
        for (int i = 17; i <= 21; i++) joined &= support.SnowHeights[i] > 0;
        Check(joined, "adjacent grains form a continuous compact snow ridge");
        for (int i = 0; i < field._flakes.Length; i++) field._flakes[i].SettleTime = 60;
        field.BuildSnowRidges();
        Check(support.SnowHeights.All(h => h == 0), "the ridge melts away after its lifetime");

        support.Alive = false;
        flake.State = FlakeState.Settling; flake.LandedOn = support; flake.OffsetX = 10;
        field.UpdateSettling(ref flake, 0.02);
        Check(flake.State == FlakeState.Detaching && flake.DetachDelay is >= 0 and <= 1.8,
            "closed windows release snow with staggered timing");
        RunFeatureChecks(Check);
        RunWindowPhysicsChecks(Check);
        RunDynamicsChecks(Check);
        RunNaturalSnowChecks(Check);
        RunMouseWindChecks(Check);
        RunShellChecks(Check);
        RunAvalancheChecks(Check);
        RunDesktopBankChecks(Check);
        RunWindUiChecks(Check);
        RunDesktopDepositChecks(Check);
        RunVersion12Checks(Check);
        IconArtwork.RunChecks(Check);
        SnowflakeArtwork.RunChecks(Check);
        OverlayWindow.RunRenderOptimizationChecks(Check);
        Log.Info($"REGRESSION PASS: {passed}/{passed}");
        return passed;
    }
}
