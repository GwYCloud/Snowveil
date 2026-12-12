using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ZenSnow;

internal sealed partial class SnowField
{
    private readonly record struct BankTarget(RectangleF Bounds);
    private readonly record struct BallInput(int Kind, double X, double Y, long Stamp);
    private volatile BankTarget[] _ballTargets = Array.Empty<BankTarget>();
    private long _ballTargetsStamp;
    private readonly ConcurrentQueue<BallInput> _ballInput = new();
    private bool _ballCaptured, _ballDragging, _ballActive;
    private double _ballX, _ballY, _ballVx, _ballVy, _ballRadius, _ballSnow;
    private long _ballLastStamp;
    private IntPtr _mouseHook;
    private MouseHookProc? _mouseHookProc;
    private delegate IntPtr MouseHookProc(int code, IntPtr message, IntPtr data);
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseHookData
    {
        public int X, Y;
        public uint MouseData, Flags, Time;
        public IntPtr ExtraInfo;
    }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int id, MouseHookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    public void StartSnowballInput()
    {
        _mouseHookProc = HandleSnowballMouse;
        _mouseHook = SetWindowsHookEx(14, _mouseHookProc, IntPtr.Zero, 0);
        if (_mouseHook == IntPtr.Zero) Log.Info("Snowball mouse hook could not be installed.");
    }

    private IntPtr HandleSnowballMouse(int code, IntPtr message, IntPtr data)
    {
        if (code < 0) return CallNextHookEx(_mouseHook, code, message, data);
        int kind = message.ToInt32();
        if (kind is not (0x0200 or 0x0204 or 0x0205))
            return CallNextHookEx(_mouseHook, code, message, data);
        var point = Marshal.PtrToStructure<MouseHookData>(data);
        double x = point.X - _virtualX, y = point.Y - _virtualY;
        long stamp = Stopwatch.GetTimestamp();
        if (kind == 0x0204 && _settings.SnowballPlay && !_settings.FreeDriftMode
            && (stamp - Interlocked.Read(ref _ballTargetsStamp)) / (double)Stopwatch.Frequency < 0.3
            && _ballTargets.Any(target => target.Bounds.Contains((float)x, (float)y)))
        {
            _ballCaptured = true;
            _ballInput.Enqueue(new BallInput(1, x, y, stamp));
            return new IntPtr(1);
        }
        if (_ballCaptured)
        {
            if (kind == 0x0205)
            {
                _ballCaptured = false;
                _ballInput.Enqueue(new BallInput(3, x, y, stamp));
                return new IntPtr(1);
            }
            if (kind == 0x0200) _ballInput.Enqueue(new BallInput(2, x, y, stamp));
        }
        return CallNextHookEx(_mouseHook, code, message, data);
    }

    private void PublishSnowballTargets()
    {
        if (!_settings.SnowballPlay || _settings.FreeDriftMode)
        {
            _ballTargets = Array.Empty<BankTarget>();
            return;
        }
        var targets = new List<BankTarget>();
        foreach (var s in _surfaces)
        {
            if (!s.Alive) continue;
            for (int i = 0; i < s.SnowHeights.Length; i++)
            {
                float height = s.SnowHeights[i];
                float x = s.Left + i * Surface.SnowStep;
                if (height < 1 || x >= s.Right || !IsExposed(s, x)) continue;
                targets.Add(new BankTarget(new RectangleF(x, s.Top - height - 2,
                    Math.Min(Surface.SnowStep, s.Right - x), height + 3)));
            }
        }
        _ballTargets = targets.ToArray();
        Interlocked.Exchange(ref _ballTargetsStamp, Stopwatch.GetTimestamp());
    }

    private void AdvanceSnowball(double dt)
    {
        while (_ballInput.TryDequeue(out var input))
        {
            if (input.Kind == 1 && !_settings.FreeDriftMode && _settings.SnowballPlay)
            {
                if (_ballActive) BurstSnowball();
                _ballActive = _ballDragging = true;
                _ballX = input.X; _ballY = input.Y;
                _ballVx = _ballVy = _ballSnow = 0;
                _ballRadius = 6;
                _ballLastStamp = input.Stamp;
                ConsumeBankSnow(input.X, input.Y);
            }
            else if (_ballActive && _ballDragging)
            {
                double seconds = Math.Max(0.001, (input.Stamp - _ballLastStamp) / (double)Stopwatch.Frequency);
                double vx = Math.Clamp((input.X - _ballX) / seconds, -1800, 1800);
                double vy = Math.Clamp((input.Y - _ballY) / seconds, -1800, 1800);
                if (input.Kind == 2)
                {
                    _ballVx = Lerp(_ballVx, vx, 0.4);
                    _ballVy = Lerp(_ballVy, vy, 0.4);
                    double distance = Math.Sqrt(Math.Pow(input.X - _ballX, 2) + Math.Pow(input.Y - _ballY, 2));
                    int samples = Math.Clamp((int)Math.Ceiling(distance / 8), 1, 16);
                    for (int i = 1; i <= samples; i++)
                        ConsumeBankSnow(Lerp(_ballX, input.X, i / (double)samples), Lerp(_ballY, input.Y, i / (double)samples));
                }
                else
                {
                    if (seconds > 0.12) _ballVx = _ballVy = 0;
                    _ballDragging = false;
                }
                _ballX = input.X; _ballY = input.Y; _ballLastStamp = input.Stamp;
            }
        }
        if (!_ballActive || _ballDragging) return;
        double oldX = _ballX, oldY = _ballY;
        _ballVy += 450 * dt;
        _ballX += _ballVx * dt;
        _ballY += _ballVy * dt;
        var display = _layout.Displays.FirstOrDefault(r => r.Contains((int)oldX, (int)oldY));
        if (display.IsEmpty || _ballX - _ballRadius <= display.Left || _ballX + _ballRadius >= display.Right
            || _ballY - _ballRadius <= display.Top || _ballY + _ballRadius >= display.Bottom)
        { BurstSnowball(); return; }
        foreach (var obstacle in _obstacles)
        {
            if (!obstacle.Visible || IsTaskbarObstacle(obstacle)) continue;
            var bounds = obstacle.Bounds;
            double left = bounds.Left - _virtualX, top = bounds.Top - _virtualY;
            var rect = RectangleF.FromLTRB((float)(left - _ballRadius), (float)(top - _ballRadius),
                (float)(bounds.Right - _virtualX + _ballRadius), (float)(bounds.Bottom - _virtualY + _ballRadius));
            if (rect.Contains((float)oldX, (float)oldY))
            {
                // A ball made on a bank starts within the radius-expanded
                // rectangle. Only a movement into that window is an impact.
                if (oldY <= top && _ballVy > 0 && _ballY >= top - _ballRadius)
                { BurstSnowball(); return; }
                continue;
            }
            if (SegmentHitsRectangle(oldX, oldY, _ballX, _ballY, rect))
            { BurstSnowball(); return; }
        }
    }

    private static bool SegmentHitsRectangle(double x0, double y0, double x1, double y1, RectangleF rect)
    {
        double low = 0, high = 1;
        ReadOnlySpan<(double P, double Q)> edges = stackalloc (double, double)[]
            { (x0 - x1, x0 - rect.Left), (x1 - x0, rect.Right - x0),
              (y0 - y1, y0 - rect.Top), (y1 - y0, rect.Bottom - y0) };
        foreach (var (p, q) in edges)
        {
            if (Math.Abs(p) < 0.000001) { if (q < 0) return false; continue; }
            double t = q / p;
            if (p < 0) low = Math.Max(low, t); else high = Math.Min(high, t);
            if (low > high) return false;
        }
        return true;
    }

    private void ConsumeBankSnow(double x, double y)
    {
        double maxRadius = _settings.SnowballMaxSize * 0.5;
        if (_ballRadius >= maxRadius) return;
        foreach (ref var f in _flakes.AsSpan())
        {
            if (f.State != FlakeState.Settling || f.LandedOn is not { Alive: true } s) continue;
            double fx = s.Left + f.OffsetX, fy = s.Top - SnowContactDepth(s, f.OffsetX);
            if (Math.Abs(fx - x) > _ballRadius + 5 || Math.Abs(fy - y) > _ballRadius + 8) continue;
            if (!IsExposed(s, fx)) continue;
            f.State = FlakeState.Inactive;
            f.LandedOn = null;
            _ballSnow += 1;
            _ballRadius = Math.Min(maxRadius, Math.Sqrt(36 + _ballSnow * 2.5));
            if (_ballRadius >= maxRadius) break;
        }
    }

    private void BurstSnowball()
    {
        if (!_ballActive) return;
        _ballActive = _ballDragging = false;
        int remaining = Math.Clamp((int)Math.Ceiling(_ballSnow), 12, 500);
        for (int i = 0; i < _flakes.Length && remaining > 0; i++)
        {
            if (_flakes[i].State != FlakeState.Inactive) continue;
            ref var f = ref _flakes[i];
            Respawn(ref f, false);
            double angle = _rng.NextDouble() * Math.PI * 2;
            double speed = 40 + _rng.NextDouble() * (80 + _ballRadius * 2);
            f.X = _ballX; f.Y = _ballY;
            f.Vx = _ballVx * 0.25 + Math.Cos(angle) * speed;
            f.Vy = _ballVy * 0.25 + Math.Sin(angle) * speed - 30;
            f.LooseSnow = true;
            f.SettleLife = _settings.MeltSeconds;
            remaining--;
        }
        _ballSnow = 0;
    }

    public bool SnowballVisible => _ballActive;
    public (double X, double Y, double Radius) Snowball => (_ballX, _ballY, _ballRadius);
}
