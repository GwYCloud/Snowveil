namespace ZenSnow;

internal sealed partial class SnowField
{
    private const int CollisionColumnWidth = 128;
    private List<Surface>[]? _collisionColumns;
    private Surface[]? _collisionSource;
    private long _contactQuery;

    private void BuildCollisionColumns()
    {
        _collisionSource = null;
        if (_surfaces.Length < 24 || _screenW <= 0) return;
        int count = Math.Clamp((int)Math.Ceiling(_screenW / CollisionColumnWidth) + 2, 3, 512);
        if (_collisionColumns == null || _collisionColumns.Length != count)
        {
            _collisionColumns = new List<Surface>[count];
            for (int i = 0; i < count; i++) _collisionColumns[i] = new List<Surface>(24);
        }
        else foreach (var column in _collisionColumns) column.Clear();
        foreach (var support in _surfaces)
        {
            if (!support.Alive) continue;
            // Index the complete swept width, including fast side sweeps.
            int first = CollisionColumn(Math.Min(support.Left, support.Motion.Tracked ? support.Motion.Left : support.Left));
            int last = CollisionColumn(Math.Max(support.Right, support.Motion.Tracked ? support.Motion.Right : support.Right));
            for (int i = first; i <= last; i++) _collisionColumns[i].Add(support);
        }
        _collisionSource = _surfaces;
    }

    private int CollisionColumn(double x) =>
        Math.Clamp((int)Math.Floor(x / CollisionColumnWidth) + 1, 0, _collisionColumns!.Length - 1);

    private CandidateEnumerator ContactCandidates(double x0, double x1)
    {
        if (_collisionSource != _surfaces || _collisionColumns == null)
            return new CandidateEnumerator(_surfaces);
        return new CandidateEnumerator(_collisionColumns, CollisionColumn(Math.Min(x0, x1)),
            CollisionColumn(Math.Max(x0, x1)), ++_contactQuery);
    }

    /// <summary>Allocation-free union of neighbouring columns, with exact collision tests afterwards.</summary>
    private struct CandidateEnumerator
    {
        private readonly Surface[]? _all;
        private readonly List<Surface>[]? _columns;
        private readonly int _last;
        private readonly long _stamp;
        private int _column, _index;
        public Surface Current { get; private set; } = null!;
        public CandidateEnumerator(Surface[] all) { _all = all; _last = 0; }
        public CandidateEnumerator(List<Surface>[] columns, int first, int last, long stamp)
        { _columns = columns; _column = first; _last = last; _stamp = stamp; }
        public readonly CandidateEnumerator GetEnumerator() => this;
        public bool MoveNext()
        {
            if (_all != null)
            {
                if (_index >= _all.Length) return false;
                Current = _all[_index++];
                return true;
            }
            while (_column <= _last)
            {
                var entries = _columns![_column];
                if (_index >= entries.Count) { _column++; _index = 0; continue; }
                var surface = entries[_index++];
                if (surface.ContactStamp == _stamp) continue;
                surface.ContactStamp = _stamp;
                Current = surface;
                return true;
            }
            return false;
        }
    }
}
