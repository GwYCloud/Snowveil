using static ZenSnow.Native;

namespace ZenSnow;

/// <summary>Previous pose and measured velocity for one completed physics frame.</summary>
internal readonly record struct MotionSample(
    int Left, int Top, int Right, int Bottom, double Vx, double Vy, long Frame);

internal readonly record struct SurfaceMotion(
    int Left, int Top, int Right, int Bottom, double Vx, double Vy, bool Tracked,
    double SmoothVx = 0, double SmoothVy = 0);

internal sealed partial class SnowField
{
    private readonly record struct Contact(Surface Surface, double Time, double X, double Y, int Side);

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    // First record every collider's motion, then simulate every grain. The result
    // does not depend on the order in which EnumWindows returned moving windows.
    private void SyncSurfaces(double dt)
    {
        _physicsFrame++;
        _collidersMoving = false;
        bool continuous = dt > 0 && dt <= 0.25;
        double seconds = Math.Clamp(dt, 1.0 / 240, 0.25);
        foreach (var obstacle in _obstacles)
        {
            var r = obstacle.Bounds;
            obstacle.Tracked = continuous && obstacle.Visible
                && _obstacleSeen.TryGetValue(obstacle.Handle, out var old) && old.Frame == _physicsFrame - 1;
            if (obstacle.Tracked)
            {
                var before = _obstacleSeen[obstacle.Handle];
                obstacle.PreviousBounds = new RECT
                {
                    Left = before.Left, Top = before.Top, Right = before.Right, Bottom = before.Bottom,
                };
            }
            else obstacle.PreviousBounds = r;
            if (obstacle.Visible)
                _obstacleSeen[obstacle.Handle] = new MotionSample(r.Left, r.Top, r.Right, r.Bottom, 0, 0, _physicsFrame);
        }
        foreach (var s in _surfaces)
        {
            if (!s.Alive) continue;
            bool tracked = continuous && _seen.TryGetValue(s.Handle, out var old)
                && old.Frame == _physicsFrame - 1;
            var before = tracked ? _seen[s.Handle]
                : new MotionSample(s.Left, s.Top, s.Right, s.Bottom, 0, 0, _physicsFrame);
            double vx = (s.Left - before.Left) / seconds;
            double vy = (s.Top - before.Top) / seconds;
            double blend = 1 - Math.Exp(-seconds / 0.045);
            double smoothVx = Lerp(before.Vx, vx, blend);
            double smoothVy = Lerp(before.Vy, vy, blend);
            s.Motion = new SurfaceMotion(before.Left, before.Top, before.Right, before.Bottom, vx, vy, tracked,
                smoothVx, smoothVy);
            if (tracked && (s.Left != before.Left || s.Top != before.Top || s.Right != before.Right || s.Bottom != before.Bottom))
                _collidersMoving = true;
            _seen[s.Handle] = new MotionSample(s.Left, s.Top, s.Right, s.Bottom, smoothVx, smoothVy, _physicsFrame);
        }
        if (_physicsFrame % 120 == 0)
        {
            foreach (var key in _seen.Where(p => p.Value.Frame < _physicsFrame - 1).Select(p => p.Key).ToArray())
                _seen.Remove(key);
            foreach (var key in _obstacleSeen.Where(p => p.Value.Frame < _physicsFrame - 1).Select(p => p.Key).ToArray())
                _obstacleSeen.Remove(key);
        }
        BuildCollisionColumns();
    }

    private static double LeftAt(Surface s, double t) => Lerp(s.Motion.Tracked ? s.Motion.Left : s.Left, s.Left, t);
    private static double RightAt(Surface s, double t) => Lerp(s.Motion.Tracked ? s.Motion.Right : s.Right, s.Right, t);
    private static double TopAt(Surface s, double t) => Lerp(s.Motion.Tracked ? s.Motion.Top : s.Top, s.Top, t);
    private static double BottomAt(Surface s, double t) => Lerp(s.Motion.Tracked ? s.Motion.Bottom : s.Bottom, s.Bottom, t);

    private static double SnowContactDepth(Surface s, double offset)
    {
        if (s.SnowHeights.Length == 0) return 2;
        double cell = Math.Clamp(offset / Surface.SnowStep, 0, s.SnowHeights.Length - 1);
        int index = (int)cell;
        double height = Lerp(s.SnowHeights[index],
            s.SnowHeights[Math.Min(index + 1, s.SnowHeights.Length - 1)], cell - index);
        return Math.Max(2, height);
    }

    private bool ExposedAt(Surface s, double x, double y, double time)
    {
        x += _virtualX; y += _virtualY;
        foreach (var obstacle in _obstacles)
        {
            if (obstacle.Handle == s.RenderOwner) break;
            if (!obstacle.Visible) continue;
            var now = obstacle.Bounds;
            var old = obstacle.Tracked ? obstacle.PreviousBounds : now;
            if (x >= Lerp(old.Left, now.Left, time) && x < Lerp(old.Right, now.Right, time)
                && y >= Lerp(old.Top, now.Top, time) && y < Lerp(old.Bottom, now.Bottom, time))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Swept relative motion against moving tops and vertical sides. Test the
    /// impact position, not the end of the segment's bounding box.
    /// </summary>
    private Contact? FirstContact(in Flake flake, double x0, double y0, double x1, double y1,
        Surface? ignored, double fromTime, bool topsOnly = false, double toTime = 1,
        bool ignoreDesktopLabels = false, bool desktopLabelsOnly = false,
        bool ignoreWindows = false, bool windowsOnly = false,
        bool ignoreTaskbar = false, bool ignoreScreenBottom = false,
        bool ignoreShellControls = false, bool shellSurfacesOnly = false)
    {
        _findCalls++;
        Contact? best = null;
        foreach (var s in ContactCandidates(x0, x1))
        {
            if (!s.Alive || ReferenceEquals(s, ignored) || s.Right <= s.Left) continue;
            if (ignoreDesktopLabels && s.Kind == SurfaceKind.Icon) continue;
            if (desktopLabelsOnly && s.Kind != SurfaceKind.Icon) continue;
            if (ignoreWindows && s.Kind == SurfaceKind.Window
                && (!s.Motion.Tracked || (s.Motion.Vx == 0 && s.Motion.Vy == 0))) continue;
            if (windowsOnly && s.Kind != SurfaceKind.Window) continue;
            if (ignoreTaskbar && s.Kind == SurfaceKind.Taskbar) continue;
            if (ignoreShellControls && s.Kind == SurfaceKind.ShellControl) continue;
            if (shellSurfacesOnly && s.Kind is not (SurfaceKind.Taskbar or SurfaceKind.ShellControl)) continue;
            if (ignoreScreenBottom && s.Kind == SurfaceKind.ScreenBottom) continue;
            if (flake.AirPlane is { Alive: true } plane && s.RenderOwner != plane.RenderOwner) continue;
            double oldLeft = LeftAt(s, fromTime), oldRight = RightAt(s, fromTime);
            double oldTop = TopAt(s, fromTime);
            double left1 = LeftAt(s, toTime), right1 = RightAt(s, toTime), top1 = TopAt(s, toTime);
            bool cooldown = flake.ReleaseCooldown > 0 && ReferenceEquals(flake.ReleasedFrom, s);
            if (!cooldown && Math.Max(x0, x1) >= Math.Min(oldLeft, left1)
                && Math.Min(x0, x1) < Math.Max(oldRight, right1))
            {
                double d0 = y0 - (oldTop - SnowContactDepth(s, x0 - oldLeft));
                double d1 = y1 - (top1 - SnowContactDepth(s, x1 - left1));
                // A bank can grow between frames around an airborne grain. Resolve
                // that shallow overlap, but never pull snow up from inside a window.
                double approach = (y1 - y0) - (top1 - oldTop);
                if (d0 > 0 && y0 <= oldTop && d1 >= 0 && approach >= -0.00001) d0 = 0;
                if (d0 <= 0.01 && d1 >= -0.01 && d1 - d0 > 0.00001)
                {
                    double local = Math.Clamp(-d0 / (d1 - d0), 0, 1);
                    double time = Lerp(fromTime, toTime, local);
                    double x = Lerp(x0, x1, local);
                    double left = LeftAt(s, time), right = RightAt(s, time);
                    double y = TopAt(s, time) - SnowContactDepth(s, x - left);
                    if (x >= left && x < right && ExposedAt(s, x, y, time)
                        && (best == null || time < best.Value.Time))
                        best = new Contact(s, time, x, y, 0);
                }
            }
            if (topsOnly || (s.Kind != SurfaceKind.Window && s.Kind != SurfaceKind.Taskbar)
                || s.Bottom <= s.Top) continue;
            for (int side = -1; side <= 1; side += 2)
            {
                double before = side < 0 ? oldLeft : oldRight;
                double after = side < 0 ? left1 : right1;
                double d0 = (x0 - before) * side, d1 = (x1 - after) * side;
                if (d0 < -0.01 || d1 > 0.01 || d0 - d1 <= 0.00001) continue;
                double local = Math.Clamp(d0 / (d0 - d1), 0, 1);
                double time = Lerp(fromTime, toTime, local);
                double y = Lerp(y0, y1, local);
                if (y < TopAt(s, time) || y >= BottomAt(s, time)) continue;
                double x = Lerp(before, after, local);
                if (!ExposedAt(s, x + side * 0.01, y, time)) continue;
                // A top contact at the same instant has priority over the corner.
                if (best == null || time < best.Value.Time - 0.000001)
                    best = new Contact(s, time, x, y, side);
            }
            // The underside can sweep into snow when a window moves down or
            // a flake travels up. The side marker 2 denotes its bottom edge.
            double oldBottom = BottomAt(s, fromTime), newBottom = BottomAt(s, toTime);
            double below0 = y0 - oldBottom, below1 = y1 - newBottom;
            if (below0 >= -0.01 && below1 <= 0.01 && below0 - below1 > 0.00001)
            {
                double local = Math.Clamp(below0 / (below0 - below1), 0, 1);
                double time = Lerp(fromTime, toTime, local), x = Lerp(x0, x1, local);
                double y = BottomAt(s, time);
                if (x >= LeftAt(s, time) && x < RightAt(s, time)
                    && ExposedAt(s, x, y + 0.01, time)
                    && (best == null || time < best.Value.Time - 0.000001))
                    best = new Contact(s, time, x, y, 2);
            }
        }
        if (best != null) _findHits++;
        return best;
    }

    // Adhesion has a finite strength. Normal dragging carries the bank; a fast
    // translation or sudden velocity change leaves grains at their old position
    // with their previous velocity, rather than teleporting them with the window.
    private static bool LosesGrip(ref Flake flake, Surface support, double dt)
    {
        if (support.Kind != SurfaceKind.Window || !support.Motion.Tracked) return false;
        // Neighbouring grains share a patch strength, but have small individual
        // differences. A bank peels into clumps instead of one rigid sheet.
        double patch = SmoothNoise(flake.OffsetX / 24 + support.Handle.ToInt64() % 251);
        double grip = 740 + 300 * patch + 50 * Math.Sin(flake.SwayPhase);
        double vx = support.Motion.SmoothVx, vy = support.Motion.SmoothVy;
        double changeX = vx - flake.Vx, changeY = vy - flake.Vy;
        double stress = Math.Max(Math.Sqrt(vx * vx + vy * vy), Math.Sqrt(changeX * changeX + changeY * changeY)) / grip;
        if (stress > 0.8)
            flake.GripStress += dt * (stress * stress - 0.64) / (0.024 + 0.040 * patch);
        else flake.GripStress *= Math.Exp(-dt * 12);
        // A very large movement cannot carry a bank through a window teleport.
        double raw = Math.Sqrt(support.Motion.Vx * support.Motion.Vx + support.Motion.Vy * support.Motion.Vy);
        return flake.GripStress >= 1 || raw > 2800;
    }

    private void ReleaseForMotion(ref Flake f, Surface support, bool fling = false)
    {
        if (fling)
        {
            double patch = SmoothNoise(f.OffsetX / 24 + support.Handle.ToInt64() % 251);
            double transfer = 0.12 + 0.22 * patch;
            f.Vx = Lerp(f.Vx, support.Motion.SmoothVx, transfer) + f.SlipVx;
            f.Vy = Lerp(f.Vy, support.Motion.SmoothVy, transfer);
            // Small, varied lift breaks up a bank; the carrier's vertical motion
            // still dominates a real upward or downward throw.
            if (Math.Abs(support.Motion.Vy) < 180)
                f.Vy -= 8 + 26 * patch;
        }
        f.State = FlakeState.Falling;
        f.LandedOn = null;
        f.FlowVx = 0;
        f.LooseSnow = true;
        f.ReleasedFrom = support;
        f.ReleaseCooldown = 0.25;
        f.DetachDelay = 0;
        f.GripStress = f.SlipVx = 0;
        f.MouseStress = 0;
        f.FlightAge = 0;
        f.Spin = (SmoothNoise(f.SwayPhase * 13 + f.X / 19) - 0.5) * 13;
        f.Vx = Math.Clamp(f.Vx, -1400, 1400);
        f.Vy = Math.Clamp(f.Vy, -280, 420);
        _releaseCount++;
    }

    private static bool AgeSnow(ref Flake f, double dt)
    {
        if (f.SettleLife <= 0) return true;
        f.SettleTime += dt;
        if (f.SettleTime < f.SettleLife) return true;
        f.State = FlakeState.Inactive;
        f.AirPlane = f.LandedOn = f.ReleasedFrom = null;
        f.Vx = f.Vy = 0;
        return false;
    }

    private void AttachAt(ref Flake f, Contact contact)
    {
        var s = contact.Surface;
        if (f.SettleLife <= 0)
        {
            f.SettleTime = 0;
            f.SettleLife = _settings.MeltSeconds;
            f.SpriteIndex = Math.Min(f.SpriteIndex + 1, 6);
        }
        f.State = FlakeState.Settling;
        f.LooseSnow = true;
        f.LandedOn = s;
        f.FlowVx = 0;
        f.AirPlane = s.ConfinesSnow ? s : null;
        f.OffsetX = Math.Clamp(contact.X - LeftAt(s, contact.Time), 0, s.Right - s.Left - 0.001);
        f.OffsetY = -SnowContactDepth(s, f.OffsetX);
        f.Vx = s.Motion.Tracked ? s.Motion.SmoothVx : 0;
        f.Vy = s.Motion.Tracked ? s.Motion.SmoothVy : 0;
        f.ReleasedFrom = null;
        f.ReleaseCooldown = 0;
        f.GripStress = f.SlipVx = 0;
        f.MouseStress = 0;
        f.ImpulseX = f.ImpulseY = 0;
        f.Spin = 0;
        s.Hits++;
    }

    private static void CarryMomentum(ref Flake f, Surface support, double dt)
    {
        // Store the grain's acquired momentum separately from its exact carried
        // position. A noisy window sample must not become an instant full-speed
        // launch. Neighbouring patches acquire momentum over slightly different
        // times, producing a continuous peel instead of a rigid fan.
        if (!support.Motion.Tracked) { f.Vx = f.Vy = 0; return; }
        double patch = SmoothNoise(f.OffsetX / 24 + support.Handle.ToInt64() % 251);
        double blend = 1 - Math.Exp(-dt / (0.075 + patch * 0.065));
        f.Vx = Lerp(f.Vx, support.Motion.SmoothVx, blend);
        f.Vy = Lerp(f.Vy, support.Motion.SmoothVy, blend);
        if (Math.Abs(f.Vx) < 0.00001) f.Vx = 0;
        if (Math.Abs(f.Vy) < 0.00001) f.Vy = 0;
    }

    private void ResolveMotion(ref Flake f, double endX, double endY, double dt, Surface? carriedBy)
    {
        double x0 = f.X, y0 = f.Y, time = _stepStart;
        double toTime = _stepEnd;
        Surface? ignored = carriedBy;
        // A side sweep may be followed by a top catch in the same frame. Bound the
        // solver so coincident / crowded windows cannot create an infinite loop.
        for (int iteration = 0; iteration < 4; iteration++)
        {
            // Desktop names receive decorative deposits without consuming the
            // atmospheric stream. Real loose grains also pass names, but never
            // create further copies when an existing bank slides off.
            bool passLabels = carriedBy == null && f.State == FlakeState.Falling;
            bool passWindows = passLabels && !f.LooseSnow && f.PassThroughWindows
                && !_settings.FreeDriftMode;
            if (passWindows)
                QueueSurfaceDeposit(ref f, x0, y0, endX, endY, time, toTime, SurfaceKind.Window);
            var found = FirstContact(in f, x0, y0, endX, endY, ignored, time, toTime: toTime,
                ignoreDesktopLabels: passLabels, ignoreWindows: passWindows,
                ignoreTaskbar: true, ignoreShellControls: true);
            if (passLabels && !f.LooseSnow)
                QueueTaskbarDeposit(ref f, x0, y0, found?.X ?? endX, found?.Y ?? endY,
                    time, found?.Time ?? toTime);
            if (passLabels && !f.LooseSnow)
                QueueDesktopDeposit(ref f, x0, y0, found?.X ?? endX, found?.Y ?? endY,
                    time, found?.Time ?? toTime);
            if (found is not { } hit) break;
            var s = hit.Surface;
            if (hit.Side == 0)
            {
                if (TopAt(s, toTime) < TopAt(s, time)) _pushCount++;
                double upwardSpeed = (TopAt(s, _stepStart) - TopAt(s, toTime))
                    / Math.Max(dt, 1.0 / 240);
                if (s.Kind == SurfaceKind.Window && carriedBy == null && upwardSpeed > 100)
                {
                    var previousSupport = f.LandedOn;
                    ReleaseForMotion(ref f, previousSupport ?? s);
                    f.Vy = -Math.Clamp(upwardSpeed * 0.75, 60, 1400);
                    f.Vx += s.Motion.SmoothVx * 0.2;
                    x0 = hit.X; y0 = hit.Y - Math.Max(1, f.Size);
                    endX = x0 + f.Vx * dt * (toTime - hit.Time);
                    endY = Math.Min(y0, TopAt(s, toTime) - Math.Max(1, f.Size));
                    carriedBy = null;
                    ignored = s;
                    time = hit.Time;
                    continue;
                }
                AttachAt(ref f, hit);
                carriedBy = s;
                endX = LeftAt(s, toTime) + f.OffsetX;
                endY = TopAt(s, toTime) + f.OffsetY;
                x0 = hit.X; y0 = hit.Y;
            }
            else if (hit.Side == 2)
            {
                double speed = Math.Max(0, (BottomAt(s, toTime) - BottomAt(s, _stepStart)) / Math.Max(dt, 1.0 / 240));
                var previousSupport = f.LandedOn;
                ReleaseForMotion(ref f, previousSupport ?? s);
                f.Vy = Math.Clamp(Math.Max(Math.Abs(f.Vy) * 0.5, speed * 0.75), 30, 1400);
                f.Vx += s.Motion.SmoothVx * 0.2;
                x0 = hit.X; y0 = hit.Y + Math.Max(1, f.Size);
                endX = x0 + f.Vx * dt * (toTime - hit.Time);
                endY = Math.Max(y0, BottomAt(s, toTime) + Math.Max(1, f.Size));
                carriedBy = null;
            }
            else
            {
                double outwardSpeed = (hit.Side < 0 ? LeftAt(s, toTime) - LeftAt(s, _stepStart)
                    : RightAt(s, toTime) - RightAt(s, _stepStart))
                    / Math.Max(dt, 1.0 / 240) * hit.Side;
                double incomingSpeed = Math.Max(0, f.Vx * hit.Side);
                var previousSupport = f.LandedOn;
                ReleaseForMotion(ref f, previousSupport ?? s);
                double variation = SmoothNoise(hit.Y / 31 + f.SwayPhase);
                f.Vx = hit.Side * Math.Clamp(Math.Max(incomingSpeed, outwardSpeed * (0.52 + variation * 0.28)), 60, 1400);
                f.Vy = Math.Min(f.Vy, -18 - variation * 40);
                double gap = Math.Clamp(f.Size, 1, 4) + 0.5;
                x0 = hit.X + hit.Side * gap; y0 = hit.Y;
                endX = (hit.Side < 0 ? LeftAt(s, toTime) : RightAt(s, toTime)) + hit.Side * gap;
                endY = hit.Y + f.Vy * dt * (toTime - hit.Time) / Math.Max(0.000001, toTime - _stepStart);
                carriedBy = null;
            }
            ignored = s;
            time = hit.Time;
            if (time >= toTime - 0.000001) break;
        }
        f.X = endX; f.Y = endY;
        if (carriedBy != null)
            CarryMomentum(ref f, carriedBy, dt);
    }

    /// <summary>
    /// Free-drift collision solver. Supports remain solid, but a hit reflects
    /// the atmospheric flake instead of converting it into a settled bank.
    /// </summary>
    private void ResolveFreeDriftMotion(ref Flake f, double endX, double endY, double dt)
    {
        double x0 = f.X, y0 = f.Y, time = _stepStart;
        double toTime = _stepEnd;
        Surface? ignored = null;
        for (int iteration = 0; iteration < 4; iteration++)
        {
            var found = FirstContact(in f, x0, y0, endX, endY, ignored, time,
                toTime: toTime, ignoreDesktopLabels: true,
                ignoreTaskbar: true, ignoreShellControls: true, ignoreScreenBottom: true);
            if (found is not { } hit) break;
            double remain = Math.Clamp(toTime - hit.Time, 0, 1);
            var s = hit.Surface;
            f.X = hit.X;
            f.Y = hit.Y;
            if (hit.Side == 0)
            {
                f.Y -= Math.Max(0.5, f.Size * 0.2);
                f.Vy = -Math.Max(18, Math.Abs(f.Vy) * 0.82);
                f.Vx *= 0.96;
                x0 = f.X;
                y0 = f.Y;
                endX = f.X + f.Vx * dt * remain;
                endY = f.Y + f.Vy * dt * remain;
            }
            else if (hit.Side == 2)
            {
                f.Y += Math.Max(0.5, f.Size * 0.2);
                f.Vy = Math.Max(18, Math.Abs(f.Vy) * 0.82);
                x0 = f.X; y0 = f.Y;
                endX = f.X + f.Vx * dt * remain;
                endY = f.Y + f.Vy * dt * remain;
            }
            else
            {
                f.X += hit.Side * Math.Max(0.5, f.Size * 0.2);
                f.Vx = hit.Side * Math.Max(18, Math.Abs(f.Vx) * 0.82);
                f.Vy *= 0.98;
                x0 = f.X;
                y0 = f.Y;
                endX = f.X + f.Vx * dt * remain;
                endY = f.Y + f.Vy * dt * remain;
            }
            ignored = s;
            time = hit.Time;
            if (remain <= 0.000001) break;
        }
        f.X = endX;
        f.Y = endY;
    }
}
