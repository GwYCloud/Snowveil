namespace ZenSnow;

internal sealed partial class SnowField
{
    private void ApplyDesktopBanks(ShellEdge[] banks, List<Surface> list, HashSet<IntPtr> used,
        bool validateOwners = true)
    {
        var previous = _surfaces.Where(s => s.Kind == SurfaceKind.Icon)
            .ToDictionary(s => s, s => (s.Left, s.Top, s.Right,
                Members: s.LabelMembers ?? new[] { s.Handle.ToInt64() }));
        var next = new List<Surface>(banks.Length);
        foreach (var edge in banks)
        {
            if (validateOwners && (!Native.IsWindowVisible(edge.Owner)
                || Native.IsIconic(edge.Owner) || IsCloaked(edge.Owner))) continue;
            var key = new IntPtr(edge.Id);
            if (!used.Add(key)) continue;
            var bounds = edge.Bounds;
            var s = GetOrCreate(key, bounds.Left - _virtualX, bounds.Top - _virtualY,
                bounds.Right - _virtualX, SurfaceKind.Icon);
            s.Bottom = bounds.Bottom - _virtualY;
            s.OwnerHandle = edge.Owner;
            s.OwnerBounds = edge.OwnerBounds;
            s.OwnerBounds.Offset(-_virtualX, -_virtualY);
            s.OwnerOffset = new Rectangle(bounds.X - edge.OwnerBounds.X, bounds.Y - edge.OwnerBounds.Y,
                bounds.Width, bounds.Height);
            s.LabelMembers = edge.Members ?? new[] { edge.Id };
            s.Interior = false;
            s.Alive = true;
            next.Add(s); list.Add(s);
        }
        bool changed = previous.Count != next.Count || next.Any(s =>
            !previous.TryGetValue(s, out var old) || old.Left != s.Left || old.Top != s.Top || old.Right != s.Right);
        if (!changed) return;
        _desktopGeometryChanged = true;
        var replacements = previous.ToDictionary(p => p.Key, p => next.Where(s =>
            s.RenderOwner == p.Key.RenderOwner && s.LabelMembers!.Intersect(p.Value.Members).Any()).ToArray());
        foreach (ref var f in _flakes.AsSpan())
        {
            if (f.State != FlakeState.Settling || f.LandedOn is not { Kind: SurfaceKind.Icon } old
                || !previous.TryGetValue(old, out var before)) continue;
            double x = before.Left + f.OffsetX;
            var candidates = replacements[old];
            // An unchanged label/group follows the icon's centre when it moves.
            // Changes in label width alone must not shift existing snow sideways.
            if (candidates.Length == 1 && candidates[0].LabelMembers!.SequenceEqual(before.Members)
                && candidates[0].Right - candidates[0].Left == before.Right - before.Left)
                x += candidates[0].Left - before.Left;
            var target = candidates.FirstOrDefault(s => x >= s.Left && x < s.Right);
            if (target == null)
            {
                if (candidates.Length == 0) continue; // Real deletion follows normal detach timing.
                f.X = x;
                ReleaseForMotion(ref f, old);
                continue;
            }
            f.LandedOn = target;
            f.OffsetX = x - target.Left;
            f.X = x;
            // The following ridge rebuild supplies the continuous merged height.
            f.Y += target.Top - before.Top;
            if (old != target) f.FlowVx = 0;
        }
        foreach (var old in previous.Keys)
            if (!next.Contains(old)) old.Alive = false;
    }
}
