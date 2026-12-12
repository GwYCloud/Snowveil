using System.Diagnostics;

namespace ZenSnow;

/// <summary>Move only two disposable probe windows through the production renderer.</summary>
internal sealed class WindowPhysicsChecks : ApplicationContext
{
    private const int GrainCount = 80;
    private readonly ProbeWindow _upper;
    private readonly ProbeWindow _lower;
    private readonly SnowField _field;
    private readonly OverlayWindow _overlay;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 20 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Rectangle _display;
    private readonly double _scale;
    private readonly Stopwatch _stageClock = new();
    private Task<bool>? _seed;
    private Task<(int Upper, int Lower, int Falling, double MeanY)>? _sample;
    private int _stage;
    private bool _disposed;
    private bool _finished;

    public WindowPhysicsChecks()
    {
        _display = Screen.PrimaryScreen!.Bounds;
        _scale = Math.Min(1, Math.Min(_display.Width / 2200.0, _display.Height / 1400.0));
        _lower = new ProbeWindow { Text = "ZenSnow · 下方承雪窗口" };
        _upper = new ProbeWindow();
        SetPose(_lower, 400, 640, 900, 500);
        SetPose(_upper, 240, 180, 900, 350);
        _lower.Show(); _upper.Show();
        var settings = SnowSettings.Load();
        settings.AutoHideFullscreen = false;
        settings.MouseInteraction = settings.ClickBurst = false;
        settings.MeltSeconds = 90;
        settings.Density = 100;
        settings.Wind = 0;
        settings.Fps = 50;
        _field = new SnowField(settings, IntPtr.Zero);
        _field.UseProbeWindows(_upper.Handle, _lower.Handle);
        _overlay = new OverlayWindow(_field);
        _overlay.HotkeyPressed += id => { if (id == 2) Finish(); };
        _overlay.Start();
        _timer.Tick += (_, _) => Tick();
        BeginStage();
        _timer.Start();
    }

    private void SetPose(Form form, int x, int y, int width, int height)
    {
        Native.SetWindowPos(form.Handle, Native.HWND_TOPMOST,
            _display.Left + (int)(x * _scale), _display.Top + (int)(y * _scale),
            (int)(width * _scale), (int)(height * _scale), Native.SWP_NOACTIVATE);
    }

    private void BeginStage()
    {
        _seed = null; _sample = null;
        SetPose(_lower, 400, 640, 900, 500);
        SetPose(_upper, _stage == 2 ? 100 : 240, 180, _stage == 2 ? 420 : 900, _stage == 2 ? 720 : 350);
        string[] titles = { "1/4 接住后静止", "2/4 下移接雪", "3/4 侧边扫雪", "4/4 快拖惯性" };
        _upper.Text = "ZenSnow · 物理验收 · " + titles[_stage];
        _upper.Status = titles[_stage];
        _lower.Status = "仅移动这两个测试窗口；不操作鼠标，不改设置。";
        _stageClock.Restart();
    }

    private void Tick()
    {
        try
        {
            if (_clock.Elapsed.TotalSeconds > 30) throw new TimeoutException("Window physics check timed out.");
            double t = _stageClock.Elapsed.TotalSeconds;
            if (_seed == null)
            {
                if (t < 0.7) return;
                IntPtr target = _stage == 2 ? _lower.Handle : _upper.Handle;
                _seed = _field.Probe(field => field.SeedProbeSnow(target, GrainCount));
                return;
            }
            if (!_seed.IsCompleted) return;
            _seed.GetAwaiter().GetResult();
            if (_stage == 1)
                SetPose(_upper, 240, 180 + (int)(540 * Math.Clamp((t - 1.2) / 2.0, 0, 1)), 900, 350);
            if (_stage == 2)
                SetPose(_upper, 100 + (int)(900 * Math.Clamp((t - 1.2) / 0.9, 0, 1)), 180, 420, 720);
            if (_stage == 3)
                SetPose(_upper, 240 + (int)(1100 * Math.Clamp((t - 1.2) / 0.16, 0, 1)), 180, 900, 350);
            double sampleAt = _stage switch { 0 => 2.8, 1 => 3.8, 2 => 2.35, _ => 1.58 };
            if (t < sampleAt) return;
            if (_sample == null)
            {
                IntPtr upper = _upper.Handle, lower = _lower.Handle;
                _sample = _field.Probe(field => field.InspectProbeSnow(upper, lower, GrainCount));
                return;
            }
            if (!_sample.IsCompleted) return;
            var state = _sample.GetAwaiter().GetResult();
            bool pass = _stage switch
            {
                0 => state.Upper == GrainCount && state.Falling == 0,
                1 => state.Lower == GrainCount && state.Upper == 0,
                2 => state.Lower == 0 && state.Falling >= GrainCount * 0.9,
                _ => state.Upper == 0 && state.Falling >= GrainCount * 0.9,
            };
            Log.Info($"WINDOW PHYSICS {(_stage + 1)}/4 {(pass ? "PASS" : "FAIL")}: " +
                $"upper={state.Upper} lower={state.Lower} falling={state.Falling} meanY={state.MeanY:F1}");
            if (!pass) throw new InvalidOperationException($"Real-window physics stage {_stage + 1} failed.");
            if (++_stage == 4)
            {
                Log.Info("WINDOW PHYSICS PASS: four scenarios; two isolated real windows; production collection/physics/GDI; no pointer input");
                Finish();
            }
            else BeginStage();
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
        _overlay.Close(); _upper.Close(); _lower.Close();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _timer.Dispose(); _overlay.Dispose(); _field.Dispose(); _upper.Dispose(); _lower.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class ProbeWindow : Form
    {
        public string Status = "";
        protected override bool ShowWithoutActivation => true;

        public ProbeWindow()
        {
            StartPosition = FormStartPosition.Manual;
            TopMost = true; ShowInTaskbar = false;
            BackColor = Color.FromArgb(18, 32, 48);
            ForeColor = Color.FromArgb(206, 235, 249);
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var font = new Font("Microsoft YaHei UI", 20, FontStyle.Regular, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(ForeColor);
            e.Graphics.DrawString(Status, font, brush, 28, 42);
        }
    }
}
