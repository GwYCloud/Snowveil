namespace ZenSnow;

internal readonly record struct FrameReport(int Frames, double Fps, double P95GapMs, double P95WorkMs, double MaxGapMs);

internal sealed partial class OverlayWindow
{
    private readonly object _measurementLock = new();
    private readonly List<double> _measuredGaps = new(2048);
    private readonly List<double> _measuredWork = new(2048);
    private volatile bool _measureFrames;

    private static double LerpCost(double a, double b, double t) => a + (b - a) * t;

    internal static double FrameInterval(double selected, double work) => Math.Max(selected, work * 1.2);

    internal void StartFrameMeasurement()
    {
        lock (_measurementLock)
        {
            _measuredGaps.Clear();
            _measuredWork.Clear();
            _measureFrames = true;
        }
    }

    private void RecordFrameMeasurement(double gap, double work)
    {
        if (!_measureFrames) return;
        lock (_measurementLock)
        {
            if (_measuredGaps.Count >= 4096) return;
            _measuredGaps.Add(gap);
            _measuredWork.Add(work);
        }
    }

    internal FrameReport ReadFrameMeasurement()
    {
        lock (_measurementLock)
        {
            if (_measuredGaps.Count == 0) return default;
            double[] gaps = _measuredGaps.Order().ToArray(), work = _measuredWork.Order().ToArray();
            int p95 = Math.Min(gaps.Length - 1, (int)Math.Ceiling(gaps.Length * 0.95) - 1);
            return new FrameReport(gaps.Length, gaps.Length / gaps.Sum(), gaps[p95] * 1000,
                work[p95] * 1000, gaps[^1] * 1000);
        }
    }
}
