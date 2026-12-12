using System.Collections.Concurrent;

namespace ZenSnow;

internal sealed partial class SnowField
{
    // Test requests execute on the physics thread, so a visual check cannot
    // replace / sample the particle pool halfway through a render frame.
    private readonly ConcurrentQueue<Action<SnowField>> _physicsProbes = new();
    private HashSet<IntPtr>? _probeWindows;
    private Action<SnowField, double>? _probeMouseInput;

    // Only the explicit visual test restricts receiving surfaces. All desktop
    // obstacles still clip drawing, and ordinary startup leaves this null.
    internal void UseProbeWindows(params IntPtr[] handles) => _probeWindows = new HashSet<IntPtr>(handles);

    internal Task<T> Probe<T>(Func<SnowField, T> inspect)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _physicsProbes.Enqueue(field =>
        {
            try { completion.TrySetResult(inspect(field)); }
            catch (Exception error) { completion.TrySetException(error); }
        });
        return completion.Task;
    }

    private void PumpPhysicsProbes()
    {
        for (int i = 0; i < 4 && _physicsProbes.TryDequeue(out var inspect); i++)
            inspect(this);
    }

    internal bool SeedProbeSnow(IntPtr handle, int count)
    {
        var s = Array.Find(_surfaces, s => s.Alive && s.Handle == handle);
        if (s == null) throw new InvalidOperationException("Probe window was not collected.");
        foreach (ref var flake in _flakes.AsSpan()) flake.State = FlakeState.Inactive;
        foreach (var support in _surfaces)
        {
            Array.Clear(support.SnowHeights);
            Array.Clear(support.SnowOpacities);
        }
        for (int i = 0; i < count; i++)
        {
            ref var f = ref _flakes[i];
            Respawn(ref f, false);
            f.X = s.Left + (s.Right - s.Left) * (0.25 + 0.5 * i / Math.Max(1, count - 1));
            f.Y = s.Top - 2;
            f.OffsetX = f.X - s.Left;
            f.OffsetY = -2;
            f.State = FlakeState.Settling;
            f.LandedOn = s;
            f.LooseSnow = true;
            f.SettleTime = 0;
            f.SettleLife = 90;
            f.Vx = f.Vy = 0;
        }
        _freeCursor = count;
        _emissionCredit = 0;
        return true;
    }

    internal bool SeedAvalancheProbe(IntPtr handle)
    {
        SeedProbeSnow(handle, 700);
        var surface = _flakes[0].LandedOn!;
        for (int i = 0; i < 700; i++)
        {
            ref var f = ref _flakes[i];
            f.OffsetX = 1 + (surface.Right - surface.Left - 2) * i / 699.0;
            f.X = surface.Left + f.OffsetX;
        }
        BuildSnowRidges();
        return true;
    }

    internal (int Resting, int Spilled) InspectAvalancheProbe(IntPtr handle)
    {
        int resting = 0, spilled = 0;
        foreach (ref readonly var f in _flakes.AsSpan(0, 700))
            if (f.State == FlakeState.Settling && f.LandedOn?.Handle == handle) resting++;
            else spilled++;
        return (resting, spilled);
    }

    internal bool BurstProbeSnow(IntPtr handle)
    {
        var s = Array.Find(_surfaces, s => s.Alive && s.Handle == handle);
        if (s == null) return false;
        int before = _flakes.Count(f => f.State != FlakeState.Inactive);
        ApplyClickBurst((s.Left + s.Right) * 0.5, s.Top - 3);
        int after = _flakes.Count(f => f.State != FlakeState.Inactive);
        if (before != after) throw new InvalidOperationException("A burst removed live particles.");
        Log.Info($"BURST CONSERVATION PASS: before={before} after={after}; real-window production interaction");
        return true;
    }

    internal bool BeginMouseWindProbe(IntPtr handle)
    {
        double began = _time;
        ResetMouseWind();
        _probeMouseInput = (field, dt) =>
        {
            var support = Array.Find(field._surfaces, s => s.Alive && s.Handle == handle);
            if (support == null) return;
            double elapsed = field._time - began;
            double width = support.Right - support.Left - 120;
            // Alternate fast sweeps with quiet intervals. Samples enter through
            // the same method as GetCursorPos, without moving the user's mouse.
            double cycle = elapsed % 2.8;
            double duration = width / 1600;
            double fraction = Math.Clamp(cycle / duration, 0, 1);
            bool reverse = ((int)(elapsed / 2.8) & 1) != 0;
            double x = support.Left + 60 + width * (reverse ? 1 - fraction : fraction);
            field.ReadMouseState(x, support.Top - 5, false, dt);
        };
        return true;
    }

    internal (int Upper, int Lower, int Falling, double MeanY) InspectProbeSnow(IntPtr upper, IntPtr lower, int count)
    {
        int onUpper = 0, onLower = 0, falling = 0;
        double y = 0;
        foreach (ref readonly var f in _flakes.AsSpan(0, count))
        {
            if (f.State == FlakeState.Settling && f.LandedOn?.Handle == upper) onUpper++;
            if (f.State == FlakeState.Settling && f.LandedOn?.Handle == lower) onLower++;
            if (f.State == FlakeState.Falling) falling++;
            y += f.Y;
        }
        string destinations = string.Join("; ", _flakes.Take(count)
            .GroupBy(f => (f.State, Handle: f.LandedOn?.Handle ?? IntPtr.Zero))
            .Select(group =>
            {
                var support = group.First().LandedOn;
                return $"{group.Key.State}:{group.Count()} handle=0x{group.Key.Handle:X} " +
                    $"class={GetClassName(group.Key.Handle)} alive={support?.Alive} top={support?.Top} " +
                    $"left={support?.Left} right={support?.Right}";
            }));
        Log.Info($"PROBE DESTINATIONS: upper=0x{upper:X} lower=0x{lower:X}; {destinations}");
        return (onUpper, onLower, falling, y / count);
    }
}
