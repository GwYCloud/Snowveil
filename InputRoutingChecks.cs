using System.Diagnostics;
using System.IO.MemoryMappedFiles;

namespace ZenSnow;

/// <summary>Hit-test an independent process under the overlay, at fixed known points.</summary>
internal static class InputRoutingChecks
{
    public static void RunTarget(string name)
    {
        using var map = MemoryMappedFile.OpenExisting(name);
        using var ready = EventWaitHandle.OpenExisting(name + ".ready");
        using var form = new ProbeForm
        {
            Text = "ZenSnow · 跨进程穿透检查",
            Bounds = new Rectangle(640, 180, 460, 260),
            StartPosition = FormStartPosition.Manual,
            TopMost = true,
            ShowInTaskbar = false,
        };
        var button = new Button
        {
            Text = "穿透检查目标", Bounds = new Rectangle(60, 65, 300, 70),
        };
        form.Controls.Add(button);
        using var presented = new System.Windows.Forms.Timer { Interval = 200 };
        form.Shown += (_, _) =>
        {
            // Shown can run before the HWND's show/Z-order transaction is visible
            // to another process. Publish readiness after the window is presented.
            presented.Start();
        };
        presented.Tick += (_, _) =>
        {
            presented.Stop();
            Native.SetWindowPos(form.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_SHOWWINDOW);
            using var view = map.CreateViewAccessor();
            view.Write(0, form.Handle.ToInt64());
            view.Write(8, button.Handle.ToInt64());
            ready.Set();
        };
        using var timeout = new System.Windows.Forms.Timer { Interval = 10000 };
        timeout.Tick += (_, _) => form.Close();
        timeout.Start();
        Application.Run(form);
    }

    public static void Run()
    {
        using var context = new CheckContext();
        Application.Run(context);
    }

    private sealed class ProbeForm : Form
    {
        protected override bool ShowWithoutActivation => true;
    }

    private sealed class CheckContext : ApplicationContext
    {
        private readonly string _name = @"Local\ZenSnow.InputCheck." + Guid.NewGuid().ToString("N");
        private readonly MemoryMappedFile _map;
        private readonly EventWaitHandle _ready;
        private readonly Process _target;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
        private SnowField? _field;
        private OverlayWindow? _overlay;
        private IntPtr _targetHandle;
        private IntPtr _buttonHandle;
        private int _phase;
        private int _checks;
        private bool _disposed;
        private bool _checkingTick;
        private bool _finished;

        public CheckContext()
        {
            _map = MemoryMappedFile.CreateNew(_name, 16);
            _ready = new EventWaitHandle(false, EventResetMode.ManualReset, _name + ".ready");
            var start = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden,
            };
            start.ArgumentList.Add("--input-target");
            start.ArgumentList.Add(_name);
            _target = Process.Start(start)!;
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
        }

        private void Tick()
        {
            if (_checkingTick || _finished) return;
            _checkingTick = true;
            try
            {
                if (_clock.Elapsed.TotalSeconds > 8)
                    throw new TimeoutException("Independent input check timed out.");
                if (_phase == 0)
                {
                    if (!_ready.WaitOne(0)) return;
                    using var view = _map.CreateViewAccessor();
                    _targetHandle = new IntPtr(view.ReadInt64(0));
                    _buttonHandle = new IntPtr(view.ReadInt64(8));
                    Verify("baseline");
                    _field = new SnowField(new SnowSettings { AutoHideFullscreen = false }, IntPtr.Zero);
                    _overlay = new OverlayWindow(_field);
                    _overlay.Start();
                    _phase++;
                    return;
                }
                Verify(_phase == 1 ? "overlay visible" : "after hide/show");
                if (_phase++ == 1)
                {
                    _overlay!.SetSnowVisible(false);
                    Verify("overlay hidden");
                    _overlay.SetSnowVisible(true);
                    return;
                }
                _timer.Stop();
                _overlay!.RefreshDesktop();
                Verify("after desktop/surface rebuild");
                _overlay.CheckResumeRecovery();
                Verify("after simulated resume");
                using (var self = Process.GetCurrentProcess())
                {
                    uint before = Native.GetGuiResources(self.Handle, 0);
                    for (int i = 0; i < 10; i++) _overlay.RefreshDesktop();
                    uint after = Native.GetGuiResources(self.Handle, 0);
                    if (after > before + 2)
                        throw new InvalidOperationException($"GDI resource growth after ten rebuilds: {before}->{after}");
                    Log.Info($"RESOURCE PASS: ten desktop rebuilds; gdiObjects={before}->{after}");
                }
                Verify("after ten repeated rebuilds");
                Log.Info($"INPUT CHECK PASS: {_checks} cross-process point checks; targetPid={_target.Id}; overlayPid={Environment.ProcessId}");
                _finished = true;
                ExitThread();
            }
            catch (Exception ex)
            {
                Environment.ExitCode = 1;
                Log.Error(ex);
                _overlay?.Hide();
                _finished = true;
                _timer.Stop();
                ExitThread();
            }
            finally { _checkingTick = false; }
        }

        private void Verify(string phase)
        {
            if (!Native.GetWindowRect(_buttonHandle, out var r))
                throw new InvalidOperationException("Target button disappeared.");
            int y = (r.Top + r.Bottom) / 2;
            foreach (int x in new[] { r.Left + 12, (r.Left + r.Right) / 2, r.Right - 12 })
            {
                var hit = Native.WindowFromPoint(new Native.POINT(x, y));
                if (Native.GetAncestor(hit, Native.GA_ROOT) != _targetHandle)
                    throw new InvalidOperationException($"Input blocked at {x},{y} ({phase}); hit=0x{hit:X}.");
                _checks++;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                _timer.Stop();
                _timer.Dispose();
                _overlay?.Dispose();
                _field?.Dispose();
                if (!_target.HasExited) _target.CloseMainWindow();
                _target.Dispose();
                _ready.Dispose();
                _map.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
