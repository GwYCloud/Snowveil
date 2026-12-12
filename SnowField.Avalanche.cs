namespace ZenSnow;

internal sealed partial class SnowField
{
    // A free bank has a finite stable slope. Its boundary is open, not a wall.
    private const double ReposeSlope = 0.65;

    private void FindBankNeighbours(Surface s)
    {
        s.LeftNeighbour = s.RightNeighbour = null;
        foreach (var other in _surfaces)
        {
            if (other == s || !other.Alive || Math.Abs(other.Top - s.Top) > 2) continue;
            if (Math.Abs(other.Right - s.Left) <= 2 && other.Left < s.Left
                && IsExposed(other, other.Right - 0.5))
                s.LeftNeighbour = other;
            if (Math.Abs(other.Left - s.Right) <= 2 && other.Right > s.Right
                && IsExposed(other, other.Left + 0.5))
                s.RightNeighbour = other;
        }
    }

    private double BankCapacity(Surface s, double offset)
    {
        double cap = s.Interior
            ? Math.Min(_settings.SnowDepth, Math.Max(3, (s.Bottom - s.Top) * 0.28))
            : _settings.SnowDepth;
        if (s.LeftNeighbour == null) cap = Math.Min(cap, Math.Max(0, offset) * ReposeSlope);
        if (s.RightNeighbour == null) cap = Math.Min(cap, Math.Max(0, s.Right - s.Left - offset) * ReposeSlope);
        return Math.Max(0.15, cap);
    }

    private static void LimitBankSlope(Surface s)
    {
        var heights = s.SnowHeights;
        float step = (float)(ReposeSlope * Surface.SnowStep);
        for (int i = 1; i < heights.Length; i++)
            heights[i] = Math.Min(heights[i], heights[i - 1] + step);
        for (int i = heights.Length - 2; i >= 0; i--)
            heights[i] = Math.Min(heights[i], heights[i + 1] + step);
    }

    private void RelaxBankProfile(Surface s)
    {
        // Move the visible volume downhill before enforcing the open boundary.
        // Repeated directional passes form a mound under a concentrated source.
        var heights = s.SnowHeights;
        float step = (float)(ReposeSlope * Surface.SnowStep);
        for (int pass = 0; pass < 24; pass++)
        {
            bool reverse = (pass & 1) != 0;
            for (int j = 0; j < heights.Length - 1; j++)
            {
                int i = reverse ? heights.Length - 2 - j : j;
                float difference = heights[i] - heights[i + 1];
                if (Math.Abs(difference) <= step) continue;
                float transfer = (Math.Abs(difference) - step) * 0.5f;
                int high = difference > 0 ? i : i + 1, low = difference > 0 ? i + 1 : i;
                float capacity = (float)BankCapacity(s, low * Surface.SnowStep);
                transfer = Math.Min(transfer, Math.Max(0, capacity - heights[low]));
                heights[high] -= transfer;
                heights[low] += transfer;
                s.SnowOpacities[low] = Math.Max(s.SnowOpacities[low], s.SnowOpacities[high]);
            }
        }
        LimitBankSlope(s);
    }

    private static double RawDepth(Surface s, double offset)
    {
        if (offset < 0 || offset >= s.Right - s.Left || s.RawSnowHeights.Length == 0) return 0;
        double cell = Math.Clamp(offset / Surface.SnowStep, 0, s.RawSnowHeights.Length - 1);
        int index = (int)cell;
        return Lerp(s.RawSnowHeights[index], s.RawSnowHeights[Math.Min(index + 1, s.RawSnowHeights.Length - 1)], cell - index);
    }

    private bool AdvanceAvalanche(ref Flake f, Surface s, double dt)
    {
        if (s.RawSnowHeights.Length == 0) return false;
        double offset = f.OffsetX;
        double raw = RawDepth(s, offset), cap = BankCapacity(s, offset);
        // Base grains on an unsaturated, gentle bank stay at rest.
        double span = Math.Min(12, Math.Max(4, (s.Right - s.Left) * 0.12));
        double left = RawDepth(s, offset - span), right = RawDepth(s, offset + span);
        double slope = (left - right) / (2 * span);
        double overload = Math.Max(0, raw - cap - 0.8);
        double acceleration = 0;
        double widthNow = s.Right - s.Left;
        double edgeZone = Math.Min(widthNow * 0.25, Math.Max(14, _settings.SnowDepth / ReposeSlope + 6));
        double leftDistance = s.LeftNeighbour == null ? offset : double.PositiveInfinity;
        double rightDistance = s.RightNeighbour == null ? widthNow - offset : double.PositiveInfinity;
        double edge = Math.Clamp(1 - Math.Min(leftDistance, rightDistance) / Math.Max(1, edgeZone), 0, 1);
        edge = edge * edge * (3 - 2 * edge);
        if (raw > 4 && (overload > 0 || Math.Abs(slope) > ReposeSlope))
        {
            double downhill = Math.Abs(left - right) > 0.7 ? Math.Sign(left - right)
                : offset < (s.Right - s.Left) * 0.5 ? -1 : 1;
            // The middle is a cohesive resting bank. Only substantial excess
            // produces slow creep; the open shoulders slide much more readily.
            double centreExcess = Math.Max(0, raw - _settings.SnowDepth * 1.8 - 2);
            double steepness = Math.Max(0, Math.Abs(slope) - ReposeSlope);
            double centre = Math.Min(12, centreExcess * 0.35) + Math.Min(70, steepness * 28);
            if (s.Kind == SurfaceKind.Icon) centre = 0;
            double shoulder = Math.Min(120, 28 + overload * 1.8
                + Math.Max(0, Math.Abs(slope) - ReposeSlope) * 18);
            acceleration = downhill * Lerp(centre, shoulder, edge);
        }
        f.FlowVx += DampedVelocity(acceleration, f.FlowVx, dt);
        double movement = f.FlowVx * dt;
        if (Math.Abs(movement) < 0.00001) return false;
        f.OffsetX += movement;
        double width = RightAt(s, _stepEnd) - LeftAt(s, _stepEnd);
        if (f.OffsetX >= 0 && f.OffsetX < width) return false;

        var neighbour = f.OffsetX < 0 ? s.LeftNeighbour : s.RightNeighbour;
        double x = LeftAt(s, _stepEnd) + f.OffsetX;
        if (neighbour is { Alive: true } && x >= neighbour.Left && x < neighbour.Right
            && IsExposed(neighbour, x))
        {
            f.LandedOn = neighbour;
            f.OffsetX = x - neighbour.Left;
            f.OffsetY = -SnowContactDepth(neighbour, f.OffsetX);
            f.X = x; f.Y = neighbour.Top + f.OffsetY;
            if (neighbour.ConfinesSnow) f.AirPlane = neighbour;
            return true;
        }
        double flow = f.FlowVx;
        f.X = x;
        f.Y = TopAt(s, _stepEnd) - 1;
        ReleaseForMotion(ref f, s);
        f.Vx += flow;
        f.Vy = Math.Max(16, f.Vy);
        f.FlowVx = 0;
        UpdateFalling(ref f, dt, _screenW, _screenH, age: false);
        return true;
    }

    private static double DampedVelocity(double acceleration, double velocity, double dt)
    {
        const double drag = 6;
        return (acceleration / drag - velocity) * (1 - Math.Exp(-dt * drag));
    }
}
