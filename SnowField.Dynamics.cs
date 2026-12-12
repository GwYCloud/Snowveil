namespace ZenSnow;

internal sealed partial class SnowField
{
    // Spatially coherent variation: no per-frame random acceleration or jitter.
    private static double SmoothNoise(double value)
    {
        static double Hash(double x)
        {
            double raw = Math.Sin(x * 127.1 + 311.7) * 43758.5453123;
            return raw - Math.Floor(raw);
        }
        double cell = Math.Floor(value), t = value - cell;
        t = t * t * (3 - 2 * t);
        return Lerp(Hash(cell), Hash(cell + 1), t);
    }

    /// <summary>Exact solution of dv/dt = acceleration - drag*v.</summary>
    private static double DampedAxis(ref double velocity, double acceleration, double drag, double dt)
    {
        double terminal = acceleration / drag;
        double decay = Math.Exp(-drag * dt);
        double travel = terminal * dt + (velocity - terminal) * (1 - decay) / drag;
        velocity = terminal + (velocity - terminal) * decay;
        return travel;
    }

    private static void QueueImpulse(ref Flake f, double x, double y, double tau)
    {
        // A short force pulse carries the bulk of the impulse. The initial fifth
        // gives immediate feedback without replacing existing momentum.
        f.Vx += x * 0.2;
        f.Vy += y * 0.2;
        f.ImpulseX += x * 0.8;
        f.ImpulseY += y * 0.8;
        f.ImpulseTau = tau;
    }

    private static void AdvanceImpulse(ref Flake f, double dt)
    {
        double fraction = 1 - Math.Exp(-dt / Math.Max(0.008, f.ImpulseTau));
        f.Vx += f.ImpulseX * fraction;
        f.Vy += f.ImpulseY * fraction;
        f.ImpulseX *= 1 - fraction;
        f.ImpulseY *= 1 - fraction;
    }
}
