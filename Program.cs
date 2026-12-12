namespace ZenSnow;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--export-snowflakes")
        {
            try { SnowflakeArtwork.Export(args[1]); }
            catch (Exception ex) { Log.Error(ex); Environment.ExitCode = 1; }
            return;
        }
        if (args.Contains("--fullscreen-scan"))
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            using var field = new SnowField(SnowSettings.Load(), IntPtr.Zero);
            using var overlay = new OverlayWindow(field);
            overlay.WriteFullscreenDiagnostics();
            return;
        }
        if (args.Length == 2 && args[0] == "--export-icons")
        {
            try { IconArtwork.Export(args[1]); }
            catch (Exception ex) { Log.Error(ex); Environment.ExitCode = 1; }
            return;
        }
        if (args.Contains("--shell-scan"))
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            var scanSettings = SnowSettings.Load();
            scanSettings.LandOnIcons = true;
            scanSettings.LandOnTaskbar = scanSettings.LandOnStatusBars = true;
            using var field = new SnowField(scanSettings, IntPtr.Zero);
            field.SetBounds(Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN), Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN),
                Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN), Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double nextReport = 2;
            while (clock.Elapsed.TotalSeconds < 12)
            {
                field.Update(1.0 / 60);
                if (clock.Elapsed.TotalSeconds >= nextReport)
                {
                    field.WriteShellDiagnostics();
                    nextReport += 2;
                }
                Thread.Sleep(16);
            }
            field.WriteShellDiagnostics();
            return;
        }
        if (args.Contains("--simulation-check"))
        {
            try { SnowField.RunSimulationCheck(); }
            catch (Exception ex) { Log.Error(ex); Environment.ExitCode = 1; }
            return;
        }
        if (args.Contains("--self-test"))
        {
            try { SnowField.RunRegressionChecks(); }
            catch (Exception ex) { Log.Error(ex); Environment.ExitCode = 1; }
            return;
        }

        if (args.Contains("--gpu-probe"))
        {
            try
            {
                using var renderer = new GpuRenderer(IntPtr.Zero, 2560, 1600);
                Log.Info("GPU PROBE PASS: D2D-associated DComp surface BeginDraw/EndDraw/Commit");
                Environment.ExitCode = 0;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                Environment.ExitCode = 1;
            }
            return;
        }

        if (args.Length == 2 && args[0] == "--input-target")
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            InputRoutingChecks.RunTarget(args[1]);
            return;
        }

        using var mutex = new Mutex(true, @"Global\Snowveil.SingleInstance", out bool created);
        if (!created)
        {
            MessageBox.Show(
                "Snowveil 已经在跑了，右下角托盘里那个雪花图标就是。",
                "Snowveil",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Contains("--scene-check"))
        {
            using var field = new SnowField(SnowSettings.Load(), IntPtr.Zero);
            field.SetBounds(Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN), Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN),
                Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN), Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN));
            field.Update(0.02);
            Log.Info(field.Describe());
            return;
        }

        if (args.Contains("--input-check"))
        {
            InputRoutingChecks.Run();
            return;
        }

        // 把系统定时器精度提到 1ms，否则 30fps 的 Timer 会抖成 15ms 的台阶
        Native.timeBeginPeriod(1);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Native.timeEndPeriod(1);

        Application.ThreadException += (_, e) => Log.Error(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error(e.ExceptionObject as Exception);

        if (args.Contains("--shell-check"))
        {
            using var shell = new ShellWindowChecks();
            Application.Run(shell);
            return;
        }
        if (args.Contains("--bank-check"))
        {
            using var bank = new BankWindowChecks();
            Application.Run(bank);
            return;
        }
        if (args.Contains("--fullscreen-check"))
        {
            using var fullscreen = new FullscreenWindowChecks();
            Application.Run(fullscreen);
            return;
        }

        if (args.Contains("--physics-window-check"))
        {
            using var physics = new WindowPhysicsChecks();
            Application.Run(physics);
            return;
        }

        if (args.Contains("--mouse-wind-check"))
        {
            using var wind = new PreviewChecks(false, motion: true, mouseWind: true);
            Application.Run(wind);
            return;
        }

        if (args.Contains("--motion-check"))
        {
            using var motion = new PreviewChecks(false, features: true, motion: true);
            Application.Run(motion);
            return;
        }

        if (args.Contains("--smoke-test") || args.Contains("--preview"))
        {
            using var preview = new PreviewChecks(args.Contains("--preview"), args.Contains("--features"));
            Application.Run(preview);
            return;
        }

        var settings = SnowSettings.Load();
        using var app = new TrayApp(settings);
        if (args.Contains("--settings")) app.ShowSettings();
        Application.Run(app);
    }
}

internal static class Log
{
    private static readonly string Path = System.IO.Path.Combine(
        AppContext.BaseDirectory, "debug.log");

    public static void Info(string message)
    {
        try
        {
            File.AppendAllText(Path, $"[{DateTime.Now:HH:mm:ss}] {message}\r\n");
        }
        catch { }
    }

    public static void Error(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            File.AppendAllText(Path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
        }
        catch { }
    }
}
