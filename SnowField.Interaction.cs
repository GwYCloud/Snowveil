using static ZenSnow.Native;

namespace ZenSnow;

internal sealed partial class SnowField
{
    private bool _mouseSampled;
    private bool _leftWasDown;
    private double _nextBurstTime;
    private double _appliedFlakeSize;
    private double _appliedMeltSeconds;

    private void PollMouse(double dt)
    {
        if (_probeMouseInput != null) { _probeMouseInput(this, dt); return; }
        if (!_settings.MouseInteraction && !_settings.ClickBurst)
        {
            ResetMouseWind();
            return;
        }
        if (!GetCursorPos(out var cursor))
        {
            ResetMouseWind();
            return;
        }
        double wallTime = _clock.Elapsed.TotalSeconds;
        // The renderer pauses during fullscreen/hidden scenes. Do not connect
        // the pointer positions across that pause into an artificial wind trail.
        if (wallTime - _lastMouseWallTime > 0.2) ResetMouseWind();
        _lastMouseWallTime = wallTime;
        // Poll only the current high bit. No hooks, input capture or input injection.
        int button = GetSystemMetrics(23) != 0 ? 0x02 : VK_LBUTTON;
        bool down = (GetAsyncKeyState(button) & 0x8000) != 0;
        double x = cursor.X - _virtualX;
        double y = cursor.Y - _virtualY;
        ReadMouseState(x, y, down, dt);
    }

    private void ReadMouseState(double x, double y, bool down, double dt)
    {
        RecordMouseWind(x, y, dt);
        bool burst = _settings.ClickBurst && _mouseSampled && down && !_leftWasDown
            && _time >= _nextBurstTime;
        _mouseSampled = true;
        _mouseX = x; _mouseY = y;
        _leftWasDown = down;
        if (burst) _nextBurstTime = _time + 0.12;
        if (burst) ApplyClickBurst(x, y);
    }

    private void ApplyClickBurst(double x, double y)
    {
        const double radius = 115;
        for (int i = 0; i < _flakes.Length; i++)
        {
            ref var f = ref _flakes[i];
            if (f.State == FlakeState.Inactive) continue;
            if (!IsFlakeVisible(in f)) continue;
            double dx = f.X - x, dy = f.Y - y;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance >= radius) continue;
            double strength = 1 - distance / radius;
            strength = strength * strength * (3 - 2 * strength);
            double nx = distance > 0.01 ? dx / distance : (Math.Cos(f.SwayPhase) >= 0 ? 1 : -1);
            double ny = distance > 0.01 ? dy / distance : -0.5;
            {
                bool attached = f.State is FlakeState.Settling or FlakeState.Detaching;
                // A second click must retain the rendering plane of already
                // released snow. Otherwise it vanishes behind its own window.
                f.ReleasedFrom = f.LandedOn ?? f.ReleasedFrom;
                if (f.ReleasedFrom != null) f.ReleaseCooldown = 0.25;
                f.State = FlakeState.Falling;
                f.LandedOn = null;
                // Atmospheric snow remains in the continuous snowfall stream;
                // turning all of it into heavy, disposable bank snow made clicks
                // rapidly empty the sky and stop replenishing it.
                f.LooseSnow |= attached;
                f.DetachDelay = 0;
                f.GripStress = f.SlipVx = 0;
                f.MouseStress = 0;
                f.FlightAge = 0;
                double patch = SmoothNoise(f.X / 27 + f.Y / 39);
                double mass = Math.Clamp(3.4 / (f.Size + 0.8), 0.6, 1.25);
                double speed = (65 + 170 * strength) * mass * (0.78 + 0.44 * patch);
                double angle = (patch - 0.5) * 0.48;
                double rx = nx * Math.Cos(angle) - ny * Math.Sin(angle);
                double ry = nx * Math.Sin(angle) + ny * Math.Cos(angle);
                // A ledge can only eject a bank upwards/outwards. A click just
                // above it must not drive the entire bank down into its owner.
                if (attached) ry = -Math.Max(0.24, Math.Abs(ry) * 0.72);
                QueueImpulse(ref f, rx * speed, ry * speed - 28 - 24 * patch, 0.022 + patch * 0.025);
                f.Spin += (patch - 0.5) * 14;
                // Released snow begins above the ridge; it cannot instantly re-land.
                if (attached) f.Y -= 1;
            }
        }
    }

    private void ApplyParticleSettings()
    {
        if (_appliedMeltSeconds > 0 && _appliedMeltSeconds != _settings.MeltSeconds)
            for (int i = 0; i < _flakes.Length; i++)
                if (_flakes[i].State == FlakeState.Settling)
                    _flakes[i].SettleLife = _settings.MeltSeconds;
        _appliedMeltSeconds = _settings.MeltSeconds;
        double size = _settings.FlakeSize;
        if (_appliedFlakeSize > 0 && Math.Abs(size - _appliedFlakeSize) > 0.0001)
        {
            double ratio = size / _appliedFlakeSize;
            for (int i = 0; i < _flakes.Length; i++)
            {
                _flakes[i].Size *= ratio;
                _flakes[i].SpriteIndex = PickSpriteIndex(_flakes[i].Size);
            }
        }
        _appliedFlakeSize = size;
    }
}
