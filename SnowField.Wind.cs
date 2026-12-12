namespace ZenSnow;

internal sealed partial class SnowField
{
    private double _windStrength = double.NaN, _windDirection = double.NaN;
    private double _windX, _windY;

    private (double X, double Y) WindVelocity(double phase)
    {
        if (_windStrength != _settings.Wind || _windDirection != _settings.WindDirection)
        {
            _windStrength = _settings.Wind;
            _windDirection = _settings.WindDirection;
            double angle = _windDirection * Math.PI / 180;
            _windX = Math.Cos(angle) * _windStrength * 65;
            _windY = Math.Sin(angle) * _windStrength * 65;
            if (Math.Abs(_windX) < 0.00001) _windX = 0;
            if (Math.Abs(_windY) < 0.00001) _windY = 0;
            Log.Info($"WIND FIELD: strength={_windStrength:F2} direction={_windDirection:F0}"
                + $" velocity={_windX:F1},{_windY:F1}");
        }
        double gust = 1 + 0.08 * Math.Sin(_time * 0.62 + phase * 0.3)
            + 0.035 * Math.Sin(_time * 0.19 + phase);
        // Each flake keeps its own wind exposure throughout its flight. Roughly
        // one fifth drift in sheltered air, so even a strong sideways wind has
        // almost vertical flakes. The rest retain the configured prevailing wind.
        // Phase zero is the unmodified field vector, useful for diagnostics.
        double seed = phase / (Math.PI * 2);
        seed -= Math.Floor(seed);
        double randomness = Math.Clamp(_settings.FallRandomness, 0, 1);
        double sheltered = 0.015 + 0.12 * randomness;
        double exposure = phase == 0 ? 1 : seed < 0.22
            ? sheltered + 0.06 * seed / 0.22
            : (1 - randomness * 0.35) + (0.7 + randomness * 0.3) * (seed - 0.22) / 0.78;
        double turn = phase == 0 ? 0
            : (SmoothNoise(phase * 11.7 + _time * 0.16) - 0.5) * (0.42 + randomness * 0.45);
        double cos = Math.Cos(turn), sin = Math.Sin(turn);
        return ((_windX * cos - _windY * sin) * gust * exposure,
            (_windX * sin + _windY * cos) * gust * exposure);
    }

    private void SpawnInWind(ref Flake f, Rectangle display, bool scattered)
    {
        var wind = WindVelocity(f.SwayPhase);
        // Use this grain's exposure for both its entry edge and initial velocity;
        // sheltered grains must not all enter with a horizontal launch impulse.
        double vx = wind.X, vy = 118 * _settings.Speed + wind.Y;
        double horizontalFlux = Math.Abs(vx) * display.Height;
        double verticalFlux = Math.Abs(vy) * display.Width;
        bool side = _rng.NextDouble() * Math.Max(1, horizontalFlux + verticalFlux) < horizontalFlux;
        if (side)
        {
            f.X = vx > 0 ? display.Left - 12 : display.Right + 12;
            f.Y = display.Top + _rng.NextDouble() * display.Height;
        }
        else
        {
            f.X = display.Left + _rng.NextDouble() * display.Width;
            f.Y = vy >= 0
                ? display.Top - 12 - _rng.NextDouble() * 50
                : display.Bottom + 12 + _rng.NextDouble() * 12;
            if (scattered)
                f.Y = vy >= 0 ? display.Top + _rng.NextDouble() * Math.Min(display.Height * 0.5, 220)
                    : display.Bottom - _rng.NextDouble() * Math.Min(display.Height * 0.5, 220);
        }
        double speed = 0.55 + _rng.NextDouble() * 0.2;
        f.Vx = vx * speed;
        f.Vy = vy * speed;
    }
}
