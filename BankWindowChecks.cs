using System.Diagnostics;

namespace ZenSnow;

/// <summary>Only disposable probe windows move; no physical input or unrelated app changes.</summary>
internal sealed class BankWindowChecks : ApplicationContext
{
    private readonly Form _sample;
    private readonly SnowField _field;
    private readonly OverlayWindow _overlay;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Task<bool>? _seed;
    private Task<(int Resting, int Spilled)>? _inspect;
    private bool _finished, _disposed;
    private bool _announced;
    private int _stage;
    private double _checkAt;

    public BankWindowChecks()
    {
        _sample = new ProbeForm
        {
            Text = "ZenSnow · 雪坡与风场检查", Bounds = new Rectangle(800, 240, 300, 460),
            BackColor = Color.FromArgb(19, 33, 47), ForeColor = Color.White,
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, TopMost = true,
            AutoScaleMode = AutoScaleMode.None,
        };
        _sample.Controls.Add(new Label { Text = "雪坡与自由落雪\n\n满堆后从两边滑落。\n脱落的雪同样受风。",
            Font = new Font("Microsoft YaHei UI", 13), AutoSize = true, Location = new Point(25, 55) });
        _sample.Show();
        Native.SetWindowPos(_sample.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
        var settings = SnowSettings.Load();
        settings.Wind = 0.8; settings.WindDirection = 0;
        settings.MouseInteraction = settings.ClickBurst = settings.AutoHideFullscreen = false;
        settings.Density = 100; settings.SnowDepth = 14; settings.Fps = 60;
        _field = new SnowField(settings, IntPtr.Zero);
        _field.UseProbeWindows(_sample.Handle);
        _overlay = new OverlayWindow(_field);
        _overlay.HotkeyPressed += id => { if (id == 2) Finish(); };
        _overlay.Start();
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    private void Tick()
    {
        if (_finished) return;
        try
        {
            double seconds = _clock.Elapsed.TotalSeconds;
            if (seconds > 30) throw new TimeoutException("Bank check timed out.");
            if (_stage == 0)
            {
                if (seconds < 0.8) return;
                if (_seed == null)
                {
                    var hwnd = _sample.Handle;
                    _seed = _field.Probe(f => f.SeedAvalancheProbe(hwnd));
                    return;
                }
                if (!_seed.IsCompleted) return;
                _seed.GetAwaiter().GetResult();
                _checkAt = seconds + 14;
                _overlay.StartFrameMeasurement();
                _stage++;
            }
            else if (_stage == 1)
            {
                if (seconds > _checkAt - 5 && !_announced)
                {
                    _announced = true;
                    Log.Info("BANK VISUAL: overflow scene ready; rightward unified wind; no pointer input");
                }
                if (seconds < _checkAt) return;
                if (_inspect == null)
                {
                    var hwnd = _sample.Handle;
                    _inspect = _field.Probe(f => f.InspectAvalancheProbe(hwnd));
                    return;
                }
                if (!_inspect.IsCompleted) return;
                var state = _inspect.GetAwaiter().GetResult();
                if (state.Spilled < 20) throw new InvalidOperationException($"No meaningful physical overflow: {state}.");
                var report = _overlay.ReadFrameMeasurement();
                Log.Info($"BANK WINDOW PASS: seeded=700 resting={state.Resting} spilled={state.Spilled};"
                    + $" fps={report.Fps:F1} p95WorkMs={report.P95WorkMs:F2} p95GapMs={report.P95GapMs:F2}");
                // Test the production detector and visibility transition with a
                // real borderless HWND. This does not test foreground switching.
                _sample.FormBorderStyle = FormBorderStyle.None;
                var screen = Screen.PrimaryScreen!.Bounds;
                Native.SetWindowPos(_sample.Handle, Native.HWND_TOPMOST, screen.X, screen.Y,
                    screen.Width, screen.Height, Native.SWP_NOACTIVATE);
                _checkAt = seconds + 0.4;
                _stage++;
            }
            else if (_stage == 2 && seconds >= _checkAt)
            {
                bool detected = _overlay.DetectFullscreenWindow(_sample.Handle);
                _overlay.ApplyFullscreenVisibility(detected);
                if (!detected || !_overlay.HiddenForFullscreen || _overlay.Visible)
                    throw new InvalidOperationException("Fullscreen probe did not hide the overlay.");
                Log.Info("FULLSCREEN WINDOW PASS: real borderless display-sized HWND detected; production overlay hidden");
                _sample.FormBorderStyle = FormBorderStyle.Sizable;
                Native.SetWindowPos(_sample.Handle, Native.HWND_TOPMOST, 800, 240, 300, 460, Native.SWP_NOACTIVATE);
                _checkAt = seconds + 0.4; _stage++;
            }
            else if (_stage == 3 && seconds >= _checkAt)
            {
                bool detected = _overlay.DetectFullscreenWindow(_sample.Handle);
                _overlay.ApplyFullscreenVisibility(detected);
                if (detected || _overlay.HiddenForFullscreen || !_overlay.Visible)
                    throw new InvalidOperationException("Overlay did not recover after leaving fullscreen.");
                Log.Info("FULLSCREEN WINDOW PASS: returning to ordinary bounds restores production overlay; no foreground/input injection");
                Finish();
            }
        }
        catch (Exception error) { Log.Error(error); Environment.ExitCode = 1; Finish(); }
    }

    private void Finish()
    {
        if (_finished) return;
        _finished = true; _timer.Stop(); _overlay.Close(); _sample.Close(); ExitThread();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true; _timer.Dispose(); _overlay.Dispose(); _field.Dispose(); _sample.Dispose();
        }
        base.Dispose(disposing);
    }
    private sealed class ProbeForm : Form { protected override bool ShowWithoutActivation => true; }
}
