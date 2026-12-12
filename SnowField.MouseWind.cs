namespace ZenSnow;

internal sealed partial class SnowField
{
    private readonly record struct MouseWake(
        double X0, double Y0, double Dx, double Dy, double LengthSquared,
        double Vx, double Vy, double Radius, double Born, double Duration, double Weight = 0);
    private readonly List<MouseWake> _mouseWakes = new(96);
    private double _mouseX, _mouseY;
    private double _lastMouseWallTime = double.NegativeInfinity;
    private RectangleF _mouseWakeBounds;

    private void ResetMouseWind()
    {
        _mouseWakes.Clear();
        _mouseWakeBounds = RectangleF.Empty;
        _mouseSampled = false;
    }

    private void RecordMouseWind(double x, double y, double dt)
    {
        if (!_settings.MouseInteraction)
        {
            _mouseWakes.Clear();
            _mouseWakeBounds = RectangleF.Empty;
            return;
        }
        double dx = x - _mouseX, dy = y - _mouseY;
        double length = Math.Sqrt(dx * dx + dy * dy);
        // First samples, long stalls and pointer warps are not sweeping gestures.
        if (!_mouseSampled || dt <= 0 || dt > 0.2 || length > 900) return;
        double speed = length / dt;
        if (speed < 35 || length < 0.25) return;
        double velocity = Math.Min(420, speed * 0.34);
        double radius = (48 + 38 * Math.Clamp(speed / 1400, 0, 1)) * _settings.MouseWindRadius;
        // Resample long input segments into the same short path pieces. Otherwise
        // a low frame rate leaves a thick capsule along an entire long jump and
        // gives each bank substantially more wind than the same gesture at 120fps.
        int steps = Math.Clamp((int)Math.Ceiling(Math.Max(length / 16, dt * 120 - 0.000001)), 1, 32);
        for (int step = 0; step < steps; step++)
        {
            if (_mouseWakes.Count == 96) _mouseWakes.RemoveAt(0);
            double t = step / (double)steps;
            _mouseWakes.Add(new MouseWake(_mouseX + dx * t, _mouseY + dy * t,
                dx / steps, dy / steps, length * length / (steps * steps),
                dx / length * velocity, dy / length * velocity, radius,
                _time - dt * (1 - (step + 1.0) / steps), dt / steps));
        }
    }

    private void PrepareMouseWind()
    {
        if (!_settings.MouseInteraction)
        {
            _mouseWakes.Clear();
            _mouseWakeBounds = RectangleF.Empty;
            return;
        }
        _mouseWakeBounds = RectangleF.Empty;
        for (int i = _mouseWakes.Count - 1; i >= 0; i--)
        {
            var wake = _mouseWakes[i];
            double lifetime = 0.85 * _settings.MouseWindDuration;
            if (_time - wake.Born >= lifetime) { _mouseWakes.RemoveAt(i); continue; }
            double age = Math.Max(0, _time - wake.Born);
            _mouseWakes[i] = wake with { Weight = Math.Exp(-age / 0.23)
                * Math.Clamp((lifetime - age) / Math.Max(0.2, lifetime * 0.24), 0, 1)
                * wake.Duration / 0.035 * _settings.MouseWindStrength };
            var bounds = RectangleF.FromLTRB(
                (float)(Math.Min(wake.X0, wake.X0 + wake.Dx) - wake.Radius),
                (float)(Math.Min(wake.Y0, wake.Y0 + wake.Dy) - wake.Radius),
                (float)(Math.Max(wake.X0, wake.X0 + wake.Dx) + wake.Radius),
                (float)(Math.Max(wake.Y0, wake.Y0 + wake.Dy) + wake.Radius));
            _mouseWakeBounds = _mouseWakeBounds.IsEmpty ? bounds : RectangleF.Union(_mouseWakeBounds, bounds);
        }
    }

    private (double X, double Y) MouseWindAt(in Flake f)
    {
        if (_mouseWakes.Count == 0 || !_settings.MouseInteraction
            || !_mouseWakeBounds.Contains((float)f.X, (float)f.Y)) return (0, 0);
        // Wind only touches snow the user can actually see. A foreground window
        // shields the banks behind it; it cannot be brushed through the app.
        if (!IsFlakeVisible(in f)) return (0, 0);
        double sum = 0, vx = 0, vy = 0;
        double curl = (SmoothNoise(f.SwayPhase * 3 + _time * 0.4) - 0.5) * 0.22;
        foreach (var wake in _mouseWakes)
        {
            if (f.X < Math.Min(wake.X0, wake.X0 + wake.Dx) - wake.Radius
                || f.X > Math.Max(wake.X0, wake.X0 + wake.Dx) + wake.Radius
                || f.Y < Math.Min(wake.Y0, wake.Y0 + wake.Dy) - wake.Radius
                || f.Y > Math.Max(wake.Y0, wake.Y0 + wake.Dy) + wake.Radius) continue;
            double t = Math.Clamp(((f.X - wake.X0) * wake.Dx + (f.Y - wake.Y0) * wake.Dy)
                / wake.LengthSquared, 0, 1);
            double dx = f.X - wake.X0 - wake.Dx * t, dy = f.Y - wake.Y0 - wake.Dy * t;
            double squared = (dx * dx + dy * dy) / (wake.Radius * wake.Radius);
            if (squared >= 1) continue;
            double weight = (1 - squared) * (1 - squared) * wake.Weight;
            // A little curl varies coherently across the trail, without choosing
            // a new random direction every frame or replacing the flake's momentum.
            vx += (wake.Vx - wake.Vy * curl) * weight;
            vy += (wake.Vy + wake.Vx * curl) * weight;
            sum += weight;
        }
        if (sum < 0.000001) return (0, 0);
        double scale = (1 - Math.Exp(-sum)) / sum;
        return (vx * scale, vy * scale);
    }

    private bool AdvanceMouseBankWind(ref Flake f, Surface support, double dt)
    {
        var wind = MouseWindAt(in f);
        if (wind.X == 0 && wind.Y == 0 && f.MouseStress <= 0) return false;
        double speed = Math.Sqrt(wind.X * wind.X + wind.Y * wind.Y);
        double patch = SmoothNoise(f.OffsetX / 17 + f.SwayPhase * 0.3);
        double excess = Math.Max(0, speed - 55 - patch * 55);
        f.MouseStress = Math.Max(0, f.MouseStress * Math.Exp(-dt * 5)
            + dt * excess / (18 + patch * 45));
        // Light brushes slide grains along the ledge through the normal open
        // slope solver. Strong, sustained local gusts peel varied patches away.
        f.FlowVx += wind.X * 3.2 * dt;
        if (f.MouseStress < 1) return false;
        double sliding = f.FlowVx;
        ReleaseForMotion(ref f, support);
        f.Vx += sliding;
        f.Y -= 0.7;
        double lift = Math.Clamp(12 + speed * 0.28 + Math.Max(0, -wind.Y) * 0.35, 12, 110);
        QueueImpulse(ref f, wind.X * (0.55 + patch * 0.25), -lift, 0.055 + patch * 0.035);
        UpdateFalling(ref f, dt, _screenW, _screenH, age: false);
        return true;
    }
}
