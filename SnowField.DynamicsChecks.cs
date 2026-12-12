namespace ZenSnow;

internal sealed partial class SnowField
{
    private static void RunDynamicsChecks(Action<bool, string> check)
    {
        double v1 = 700, v2 = 700, x1 = 0, x2 = 0;
        x1 += DampedAxis(ref v1, 12, 1.1, 0.5);
        for (int i = 0; i < 60; i++) x2 += DampedAxis(ref v2, 12, 1.1, 1.0 / 120);
        check(Math.Abs(x1 - x2) < 0.000001 && Math.Abs(v1 - v2) < 0.000001,
            "air drag follows the same analytic path regardless of frame subdivision");

        var pulse = new Flake();
        QueueImpulse(ref pulse, 300, -180, 0.035);
        check(pulse.Vx > 0 && pulse.Vx < 120 && pulse.ImpulseX > 180,
            "an explosion starts immediately while most force is spread over a short pulse");
        for (int i = 0; i < 60; i++) AdvanceImpulse(ref pulse, 1.0 / 120);
        check(Math.Abs(pulse.Vx - 300) < 0.001 && Math.Abs(pulse.Vy + 180) < 0.001,
            "a smooth force pulse conserves its total impulse");
        pulse.Vx = 500;
        QueueImpulse(ref pulse, 150, 0, 0.035);
        check(pulse.Vx > 500, "explosions add to existing momentum instead of overwriting it");

        using var field = new SnowField(new SnowSettings { Wind = 0, MouseInteraction = true }, IntPtr.Zero);
        field.SetBounds(1200, 900, 0, 0);
        field._surfaces = Array.Empty<Surface>();
        field._obstacles = Array.Empty<WindowObstacle>();
        field._flakes = new[] { new Flake { X = 150, Y = 100, Vx = 900, Size = 3, State = FlakeState.Falling } };
        field.ReadMouseState(60, 100, false, 0.02);
        field.ReadMouseState(150, 100, false, 0.02);
        field.PrepareMouseWind();
        field.UpdateFalling(ref field._flakes[0], 0.02, 1200, 900);
        check(field._flakes[0].Vx > 800, "pointer wind does not abruptly clamp a fast thrown grain to 180px/s");
        field.ResetMouseWind();

        var support = new Surface
        {
            Handle = new IntPtr(77), Alive = true, Kind = SurfaceKind.Window,
            Left = 100, Right = 1000, Top = 300, Bottom = 700,
        };
        field._surfaces = new[] { support };
        field._flakes = Enumerable.Range(0, 120).Select(i => new Flake
        {
            State = FlakeState.Settling, LandedOn = support, X = 150 + i * 6, Y = 298,
            OffsetX = 50 + i * 6, SettleLife = 60, Size = 2.5 + i % 4 * 0.3,
            SwayPhase = i * 0.7, LooseSnow = true,
        }).ToArray();
        field.SyncSurfaces(0.02);
        var released = new List<int>();
        for (int frame = 0; frame < 14; frame++)
        {
            support.Left += 22; support.Right += 22;
            field.SyncSurfaces(0.02);
            foreach (ref var flake in field._flakes.AsSpan())
                if (flake.State == FlakeState.Settling) field.UpdateSettling(ref flake, 0.02);
            released.Add(field._flakes.Count(f => f.State == FlakeState.Falling));
        }
        check(released.Distinct().Count() > 3 && released[^1] > 90,
            "a fast dragged bank sheds over multiple frames rather than detaching as one rigid sheet");
        check(field._flakes.Where(f => f.State == FlakeState.Falling).Select(f => Math.Round(f.Vx)).Distinct().Count() > 12,
            "shed clumps have varied momentum instead of an identical fan of velocities");

        var flight = new Flake { X = 1238, Y = 100, Vx = 1000, Size = 3, State = FlakeState.Falling, LooseSnow = true };
        field._surfaces = Array.Empty<Surface>();
        field.UpdateFalling(ref flight, 0.02, 1200, 900);
        check(flight.State == FlakeState.Inactive && flight.X > 1200,
            "thrown snow exits the display instead of teleporting to its opposite side");

        byte[] original = OverlayWindow.MakeSprite(10);
        byte[] shifted = OverlayWindow.ShiftMask(original, 10, 0.25, 0.5);
        (double X, double Y, double Mass) Center(byte[] mask, int size)
        {
            double sx = 0, sy = 0, sum = 0;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            { double alpha = mask[y * size + x]; sum += alpha; sx += alpha * x; sy += alpha * y; }
            return (sx / sum, sy / sum, sum);
        }
        var a = Center(original, 10); var b = Center(shifted, 11);
        check(Math.Abs(b.X - a.X - 0.25) < 0.02 && Math.Abs(b.Y - a.Y - 0.5) < 0.02,
            "cached subpixel masks move a quarter pixel without rounding to a whole pixel");
        check(Math.Abs(b.Mass / a.Mass - 1) < 0.01,
            "subpixel movement preserves sprite brightness instead of making snow flicker");
        check(Math.Abs(OverlayWindow.FrameInterval(1.0 / 60, 0.005) - 1.0 / 60) < 0.000001,
            "a 5ms render workload keeps the selected 60fps cadence during window movement");
        check(OverlayWindow.FrameInterval(1.0 / 60, 0.030) >= 0.036,
            "frame pacing yields when actual work exceeds the selected frame budget");

        field._obstacles = new[]
        {
            new WindowObstacle { Handle = support.Handle, Visible = true,
                Bounds = new Native.RECT { Left = 100, Right = 1000, Top = 300, Bottom = 700 } },
            new WindowObstacle { Handle = new IntPtr(88), Visible = true,
                Bounds = new Native.RECT { Left = 0, Right = 1200, Top = 0, Bottom = 900 } },
        };
        var foreground = new Flake { State = FlakeState.Falling, LooseSnow = true, ReleasedFrom = support, X = 400, Y = 350 };
        check(field.IsFlakeVisible(in foreground),
            "snow released from a window remains visible in front of its source instead of disappearing inside it");
        Span<RectangleF> visiblePieces = stackalloc RectangleF[64];
        int visibleCount = field.GetVisiblePieces(new RectangleF(397, 347, 6, 6), visiblePieces, support);
        check(visibleCount == 1, "the thrown-snow rendering plane ignores its source and lower windows");
        field._obstacles = new[]
        {
            new WindowObstacle { Handle = new IntPtr(99), Visible = true,
                Bounds = new Native.RECT { Left = 300, Right = 500, Top = 200, Bottom = 450 } },
            field._obstacles[0],
        };
        check(!field.IsFlakeVisible(in foreground)
            && field.GetVisiblePieces(new RectangleF(397, 347, 6, 6), visiblePieces, support) == 0,
            "a genuinely higher window still occludes thrown foreground snow");

        // A lower moving bank can still overlap a grain after it transfers to a
        // stationary receiver. The old bank is separating, so overlap correction
        // must not glue that grain back onto its former carrier.
        field._obstacles = Array.Empty<WindowObstacle>();
        support.Left = 100; support.Right = 1000; support.Top = 260; support.Bottom = 700;
        support.SnowHeights = Enumerable.Repeat(16f, 302).ToArray();
        field._surfaces = new[] { support };
        field._seen.Clear(); field.SyncSurfaces(0.02);
        support.Top += 8; support.Bottom += 8; field.SyncSurfaces(0.02);
        check(field.FindSurface(400, 400, 258, 258) == null,
            "a separating old bank cannot recapture snow by shallow-overlap correction after a transfer");
    }
}
