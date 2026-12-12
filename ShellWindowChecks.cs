using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ZenSnow;

/// <summary>Real child-HWND status bar, production collector, physics and renderer.</summary>
internal sealed class ShellWindowChecks : ApplicationContext
{
    private readonly SampleWindow _sample = new();
    private readonly StatusProbe _bar = new() { Dock = DockStyle.Bottom, Height = 40 };
    private readonly SnowField _field;
    private readonly OverlayWindow _overlay;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly double _cpuStart;
    private Task<(int Supports, int Hits, int Attached, int Top)>? _inspect;
    private int _stage, _oldTop, _oldHits;
    private double _nextCheck = 6;
    private bool _finished, _disposed;

    public ShellWindowChecks()
    {
        var common = new CommonControls { Size = 8, Classes = 4 };
        InitCommonControlsEx(ref common);
        _cpuStart = _process.TotalProcessorTime.TotalSeconds;
        _sample.Controls.Add(_bar);
        _sample.Show();
        Native.SetWindowPos(_sample.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
        var settings = SnowSettings.Load();
        settings.LandOnIcons = settings.LandOnTaskbar = settings.LandOnStatusBars = true;
        settings.MouseInteraction = settings.ClickBurst = settings.AutoHideFullscreen = false;
        settings.MeltSeconds = 60;
        _field = new SnowField(settings, IntPtr.Zero);
        _overlay = new OverlayWindow(_field);
        _overlay.HotkeyPressed += id => { if (id == 2) Finish(); };
        _overlay.Start();
        _overlay.StartFrameMeasurement();
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    private void Tick()
    {
        if (_finished) return;
        try
        {
            double t = _clock.Elapsed.TotalSeconds;
            if (t > 24) throw new TimeoutException("Shell window check timed out.");
            if (t < _nextCheck) return;
            if (_inspect == null)
            {
                var hwnd = _sample.Handle;
                _inspect = _field.Probe(f => f.InspectShellProbe(hwnd));
                return;
            }
            if (!_inspect.IsCompleted) return;
            var state = _inspect.GetAwaiter().GetResult();
            _inspect = null;
            if (_stage == 0)
            {
                if (state.Supports != 1 || state.Hits < 1 || state.Attached < 1)
                    throw new InvalidOperationException($"Status-bar collection / snowfall failed: {state}.");
                _oldTop = state.Top; _oldHits = state.Hits;
                Log.Info($"SHELL WINDOW PASS: native status-bar support={state.Supports} caught={state.Hits} attached={state.Attached}");
                Native.SetWindowPos(_sample.Handle, IntPtr.Zero, _sample.Left + 40, _sample.Top + 70, 0, 0,
                    Native.SWP_NOACTIVATE | Native.SWP_NOSIZE | 0x0004);
                _nextCheck = t + 2;
                _stage++;
            }
            else if (_stage == 1)
            {
                if (state.Supports != 1 || state.Top != _oldTop + 70 || state.Hits < _oldHits)
                    throw new InvalidOperationException($"Status bar did not follow its native owner: {state}.");
                Log.Info($"SHELL WINDOW PASS: child support follows owner +70px; caught={state.Hits}");
                _bar.Hide();
                _nextCheck = t + 3.5;
                _stage++;
            }
            else
            {
                if (state.Supports != 0 || state.Attached != 0)
                    throw new InvalidOperationException($"Hidden status bar left a ghost support / bank: {state}.");
                Log.Info("SHELL WINDOW PASS: hiding native child removes support and releases its bank");
                var report = _overlay.ReadFrameMeasurement();
                _process.Refresh();
                Log.Info($"SHELL PERFORMANCE: fps={report.Fps:F1} frames={report.Frames} p95GapMs={report.P95GapMs:F2}"
                    + $" p95WorkMs={report.P95WorkMs:F2} cpuOneCore={(_process.TotalProcessorTime.TotalSeconds - _cpuStart) / t * 100:F1}%"
                    + $" memoryMiB={_process.WorkingSet64 / 1048576.0:F1}; liveDesktopScanner=true");
                _ = _field.Probe(f => { f.WriteShellDiagnostics(); return true; });
                Finish();
            }
        }
        catch (Exception error)
        {
            Log.Error(error);
            Environment.ExitCode = 1;
            Finish();
        }
    }

    private void Finish()
    {
        if (_finished) return;
        _finished = true;
        _timer.Stop();
        _overlay.Close();
        _sample.Close();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _timer.Dispose(); _overlay.Dispose(); _field.Dispose(); _sample.Dispose(); _process.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class SampleWindow : Form
    {
        protected override bool ShowWithoutActivation => true;
        public SampleWindow()
        {
            Text = "ZenSnow · 系统界面检查";
            Bounds = new Rectangle(600, 150, 840, 500);
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(25, 39, 55);
            ForeColor = Color.FromArgb(215, 237, 248);
            Font = new Font("Microsoft YaHei UI", 15);
            Controls.Add(new Label
            {
                Text = "状态栏接雪检查\n\n下方是实际的 Windows 状态栏控件。\n窗口会自行平移，随后隐藏状态栏。",
                AutoSize = true, Location = new Point(42, 56),
            });
        }
    }

    private sealed class StatusProbe : Control
    {
        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ClassName = "msctls_statusbar32";
                return parameters;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CommonControls { public uint Size, Classes; }
    [DllImport("comctl32.dll")]
    private static extern bool InitCommonControlsEx(ref CommonControls controls);
}
