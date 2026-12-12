namespace ZenSnow;

internal sealed partial class SnowField
{
    private int WeatherDensity()
    {
        if (!_settings.VariableSnowfall)
        {
            _weatherDuration = 0;
            return _settings.Density;
        }
        if (_weatherDuration <= 0 || _time - _weatherStart >= _weatherDuration)
        {
            _weatherFrom = _weatherDuration <= 0 ? _settings.Density : _weatherTo;
            _weatherTo = _rng.Next(_settings.SnowfallMinimum, Math.Max(_settings.SnowfallMinimum, _settings.SnowfallMaximum) + 1);
            _weatherStart = _time;
            _weatherDuration = 12 + _rng.NextDouble() * 16;
        }
        double t = Math.Clamp((_time - _weatherStart) / _weatherDuration, 0, 1);
        double amount = Lerp(_weatherFrom, _weatherTo, t * t * (3 - 2 * t));
        return (int)Math.Clamp(amount, _settings.SnowfallMinimum, Math.Max(_settings.SnowfallMinimum, _settings.SnowfallMaximum));
    }

    private void AdvanceRotation(ref Flake f, double dt)
    {
        double direction = Math.Cos(f.SwayPhase * 3.17) >= 0 ? 1 : -1;
        double natural = direction * (0.2 + 0.55 * SmoothNoise(f.SwayPhase * 5.3));
        double flutter = Math.Sin(_time * 0.8 + f.SwayPhase) * 0.12;
        f.Rotation = (f.Rotation + (natural + flutter) * dt
            + f.Spin * (1 - Math.Exp(-dt * 0.6)) / 0.6) % (Math.PI * 2);
        f.Spin *= Math.Exp(-dt * 0.6);
    }
}
