namespace ZenSnow;

internal static class DesktopLabelBanks
{
    // A few physical pixels of whitespace between adjacent long labels are
    // one ledge. A wider gap or a different row remains an open snow edge.
    internal static ShellEdge[] Merge(IEnumerable<ShellEdge> input, ShellEdge[]? previous = null)
    {
        var labels = input.Where(e => e.Kind == SurfaceKind.Icon)
            .OrderBy(e => e.Owner.ToInt64()).ThenBy(e => e.Bounds.Top)
            .ThenBy(e => e.Bounds.Left).ThenBy(e => e.Id).ToArray();
        var parents = Enumerable.Range(0, labels.Length).ToArray();
        int Root(int i)
        {
            while (parents[i] != i) { parents[i] = parents[parents[i]]; i = parents[i]; }
            return i;
        }
        var oldGroups = new Dictionary<long, long>();
        foreach (var group in previous ?? Array.Empty<ShellEdge>())
            foreach (long member in group.Members ?? new[] { group.Id }) oldGroups[member] = group.Id;
        for (int i = 0; i < labels.Length; i++)
        for (int j = i + 1; j < labels.Length; j++)
        {
            var a = labels[i]; var b = labels[j];
            if (a.Owner != b.Owner) break;
            if (b.Bounds.Top - a.Bounds.Top > 2) break;
            int gap = Math.Max(a.Bounds.Left, b.Bounds.Left) - Math.Min(a.Bounds.Right, b.Bounds.Right);
            bool joinedBefore = oldGroups.TryGetValue(a.Id, out long oldA)
                && oldGroups.TryGetValue(b.Id, out long oldB) && oldA == oldB;
            if (gap > (joinedBefore ? 9 : 6)) continue;
            parents[Root(j)] = Root(i);
        }
        return Enumerable.Range(0, labels.Length).GroupBy(Root).Select(group =>
        {
            var members = group.Select(i => labels[i]).ToArray();
            var bounds = members.Select(e => e.Bounds).Aggregate(Rectangle.Union);
            long[] ids = members.Select(e => e.Id).Order().ToArray();
            ulong hash = 14695981039346656037UL;
            foreach (long id in ids) hash = (hash ^ unchecked((ulong)id)) * 1099511628211UL;
            long key = ids.Length == 1 ? ids[0]
                : unchecked((long)(0xc000000000000000UL | (hash & 0x3fffffffffffffffUL)));
            return members[0] with { Id = key, Bounds = bounds, Members = ids };
        }).ToArray();
    }
}
