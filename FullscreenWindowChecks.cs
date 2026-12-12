using System.Diagnostics;

namespace ZenSnow;

/// <summary>Production polling, real fullscreen HWND and a separate upper small window.</summary>
internal sealed class FullscreenWindowChecks : ApplicationContext
{
    private readonly ProbeForm _full;
    private readonly ProbeForm _small;
    private readonly SnowField _field;
    private readonly OverlayWindow _overlay;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly bool _baseline;
    private int _stage;
    private double _next = 0.6;
    private long _pausedFrames;
    private bool _finished, _disposed;

    internal FullscreenWindowChecks()
    {
        var screen = Screen.PrimaryScreen!.Bounds;
        _full = new ProbeForm
        {
            Text = "ZenSnow · 全屏背景检查", FormBorderStyle = FormBorderStyle.None,
            Bounds = screen, BackColor = Color.FromArgb(20, 42, 59), ForeColor = Color.White,
        };
        _full.Controls.Add(new Label
        {
            Text = "全屏背景 + 顶部小窗\n\n雪层应整体隐藏，侧面也不应有雪。",
            AutoSize = true, Font = new Font("Microsoft YaHei UI", 20),
            Location = new Point(screen.Width / 3, screen.Height / 2),
        });
        _small = new ProbeForm
        {
            Text = "ZenSnow · 全屏上方的小窗", BackColor = Color.FromArgb(35, 89, 98),
            ForeColor = Color.White, Bounds = new Rectangle(screen.Left + 90, screen.Top + 65, 390, 220),
        };
        _small.Controls.Add(new Label
        {
            Text = "顶部小窗仍在，全屏仍然有效。\n窗沿和侧边都不应收到飘雪。",
            AutoSize = true, Font = new Font("Microsoft YaHei UI", 12), Location = new Point(18, 45),
        });
        var settings = SnowSettings.Load();
        settings.Density = 100; settings.Wind = 2; settings.WindDirection = 0;
        settings.AutoHideFullscreen = true;
        settings.MouseInteraction = settings.ClickBurst = false;
        _field = new SnowField(settings, IntPtr.Zero);
        _overlay = new OverlayWindow(_field);
        _baseline = _overlay.DetectFullscreenScene();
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
            double now = _clock.Elapsed.TotalSeconds;
            if (now > 15) throw new TimeoutException("Fullscreen scene check timed out.");
            if (now < _next) return;
            if (_stage == 0)
            {
                _full.Show();
                _small.Show();
                Native.SetWindowPos(_small.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE);
                _next = now + 0.5; _stage++;
            }
            else if (_stage == 1)
            {
                if (_overlay.DetectFullscreenWindow(_small.Handle)
                    || !_overlay.DetectFullscreenWindow(_full.Handle)
                    || !_overlay.DetectFullscreenScene(new[] { _small.Handle, _full.Handle })
                    || !_overlay.DetectFullscreenScene()
                    || !_overlay.HiddenForFullscreen || _overlay.Visible)
                    throw new InvalidOperationException("A small upper window disabled fullscreen hiding.");
                Log.Info("FULLSCREEN SCENE PASS: actual EnumWindows polling hides snow with a small window above a separate fullscreen HWND");
                _pausedFrames = _overlay.ReadFrameMeasurement().Frames;
                _next = now + 2; _stage++;
            }
            else if (_stage == 2)
            {
                if (_overlay.ReadFrameMeasurement().Frames != _pausedFrames)
                    throw new InvalidOperationException("Snow continued rendering in a fullscreen scene.");
                Log.Info("FULLSCREEN SCENE PASS: render/physics frames remain paused for two seconds, including lateral wind");
                _full.WindowState = FormWindowState.Minimized;
                _next = now + 0.5; _stage++;
            }
            else if (_stage == 3)
            {
                if (_overlay.DetectFullscreenWindow(_full.Handle)
                    || _overlay.DetectFullscreenScene(new[] { _small.Handle, _full.Handle })
                    || _overlay.HiddenForFullscreen != _baseline
                    || (!_baseline && !_overlay.Visible))
                    throw new InvalidOperationException("Minimized fullscreen window prevented snow recovery.");
                Log.Info($"FULLSCREEN SCENE PASS: minimized probe is excluded; visibility follows remaining scene; pre-existingFullscreen={_baseline}");
                long style = Native.GetWindowLongPtr(_full.Handle, Native.GWL_EXSTYLE).ToInt64();
                Native.SetWindowLongPtr(_full.Handle, Native.GWL_EXSTYLE, new IntPtr(style | Native.WS_EX_TRANSPARENT));
                _full.WindowState = FormWindowState.Normal;
                Native.SetWindowPos(_small.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE);
                _next = now + 0.5; _stage++;
            }
            else
            {
                if (_overlay.DetectFullscreenWindow(_full.Handle)
                    || _overlay.DetectFullscreenScene(new[] { _small.Handle, _full.Handle })
                    || _overlay.HiddenForFullscreen != _baseline)
                    throw new InvalidOperationException("A click-through overlay was mistaken for fullscreen content.");
                _full.Hide();
                if (_overlay.DetectFullscreenWindow(_full.Handle))
                    throw new InvalidOperationException("Hidden fullscreen window remained active.");
                Log.Info("FULLSCREEN SCENE PASS: click-through and hidden display-sized windows do not suppress snowfall");
                Finish();
            }
        }
        catch (Exception error) { Log.Error(error); Environment.ExitCode = 1; Finish(); }
    }

    private void Finish()
    {
        if (_finished) return;
        _finished = true;
        _timer.Stop(); _overlay.Close(); _small.Close(); _full.Close(); ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _timer.Dispose(); _overlay.Dispose(); _field.Dispose(); _small.Dispose(); _full.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class ProbeForm : Form
    {
        public ProbeForm()
        {
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false; TopMost = true; AutoScaleMode = AutoScaleMode.None;
        }
        protected override bool ShowWithoutActivation => true;
    }
}
