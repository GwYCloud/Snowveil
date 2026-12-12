using System.Diagnostics;
using Microsoft.Win32;

namespace ZenSnow;

/// <summary>托盘常驻 + 菜单控制。所有可调参数都从这里改，改完立刻生效并落盘。</summary>
internal sealed class TrayApp : ApplicationContext
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Snowveil";

    private readonly SnowSettings _settings;
    private readonly SnowField _field;
    private readonly OverlayWindow _overlay;
    private readonly NotifyIcon _tray;
    private readonly Icon _trayIcon;
    private readonly ContextMenuStrip _menu;
    private bool _snowVisible = true;
    private bool _exiting;
    private bool _disposed;
    private bool _saveFailureNotified;
    private SettingsWindow? _settingsWindow;

    public TrayApp(SnowSettings settings)
    {
        _settings = settings;

        _field = new SnowField(settings, IntPtr.Zero);
        _field.StartSnowballInput();
        _overlay = new OverlayWindow(_field);

        _menu = new ContextMenuStrip
        {
            Renderer = new WinterMenuRenderer(),
            BackColor = Color.FromArgb(12, 26, 40),
            ForeColor = Color.FromArgb(229, 242, 248),
            Font = new Font("Microsoft YaHei UI", 9.25f),
            Padding = new Padding(4, 5, 4, 5),
            ShowImageMargin = true,
        };
        _menu.Opening += (_, _) => RebuildMenu();

        _trayIcon = CreateTrayIcon();
        _tray = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "Snowveil · 桌面下雪",
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _tray.DoubleClick += (_, _) => ToggleSnowVisible();

        _field.SetOwnHwnd(IntPtr.Zero); // 句柄在 Start 之后再补
        _overlay.HotkeyPressed += id =>
        {
            if (id == 1) ToggleSnowVisible();
            else if (id == 2) ExitApp();
            else if (id == 3)
                _tray.ShowBalloonTip(5000, "Snowveil 渲染已暂停",
                    "显卡设备暂时不可用。请退出后重新启动 Snowveil。", ToolTipIcon.Warning);
        };
        _overlay.FormClosed += (_, _) => ExitApp();
        _overlay.Show();
        _overlay.Start();
        _field.SetOwnHwnd(_overlay.Handle);
        _tray.Text = $"Snowveil {typeof(TrayApp).Assembly.GetName().Version?.ToString(2)} · {_overlay.RendererName}";
        if (Environment.ProcessPath is { } executable)
            Native.SHChangeNotify(0x00002000, 0x0005, executable, IntPtr.Zero);

        // Observe the actual startup registration. Launching the app must not
        // silently edit a login setting; changes belong to the explicit menu toggle.
        _settings.StartWithWindows = IsStartupEnabled();

        // 第一次跑给出一次提示，免得不知道图标藏在托盘里
        if (!File.Exists(SnowSettings.ActiveConfigPath))
        {
            _tray.ShowBalloonTip(4000, "Snowveil 已启动",
                "雪花开始飘了。右键托盘里的雪花图标，可以调数量、速度、大小和风力。",
                ToolTipIcon.Info);
        }

        RebuildMenu();
    }

    private void ToggleSnowVisible()
    {
        _snowVisible = !_snowVisible;
        _overlay.SetSnowVisible(_snowVisible);
    }

    private void RebuildMenu()
    {
        foreach (ToolStripItem item in _menu.Items.Cast<ToolStripItem>().ToArray())
            item.Dispose();
        _menu.Items.Clear();

        var show = new ToolStripMenuItem("显示雪花", null, (_, _) => ToggleSnowVisible())
        {
            Checked = _snowVisible,
        };
        _menu.Items.Add(show);
        _menu.Items.Add(new ToolStripMenuItem("自定义下雪…", null, (_, _) => ShowSettings()));
        _menu.Items.Add(new ToolStripSeparator());

        // 数量
        var density = new ToolStripMenuItem("雪花数量");
        density.DropDownItems.Add(Choice("很少 · 100", _settings.Density == 100, () => SetInt("density", 100)));
        density.DropDownItems.Add(Choice("标准 · 340", _settings.Density == 340, () => SetInt("density", 340)));
        density.DropDownItems.Add(Choice("较多 · 500", _settings.Density == 500, () => SetInt("density", 500)));
        density.DropDownItems.Add(Choice("暴雪 · 700", _settings.Density == 700, () => SetInt("density", 700)));
        _menu.Items.Add(density);

        // 速度
        var speed = new ToolStripMenuItem("下落速度");
        speed.DropDownItems.Add(Choice("慢", Near(_settings.Speed, 0.6), () => SetDouble("speed", 0.6)));
        speed.DropDownItems.Add(Choice("标准", Near(_settings.Speed, 1.0), () => SetDouble("speed", 1.0)));
        speed.DropDownItems.Add(Choice("快", Near(_settings.Speed, 1.6), () => SetDouble("speed", 1.6)));
        speed.DropDownItems.Add(Choice("很快", Near(_settings.Speed, 2.4), () => SetDouble("speed", 2.4)));
        _menu.Items.Add(speed);

        // 大小
        var size = new ToolStripMenuItem("雪花大小");
        size.DropDownItems.Add(Choice("小", Near(_settings.FlakeSize, 0.7), () => SetDouble("flakeSize", 0.7)));
        size.DropDownItems.Add(Choice("标准", Near(_settings.FlakeSize, 1.0), () => SetDouble("flakeSize", 1.0)));
        size.DropDownItems.Add(Choice("大", Near(_settings.FlakeSize, 1.5), () => SetDouble("flakeSize", 1.5)));
        _menu.Items.Add(size);

        var style = new ToolStripMenuItem("雪花形态");
        style.DropDownItems.Add(Choice("细小雪粒", _settings.Style == SnowStyle.Grain, () => SetStyle(SnowStyle.Grain)));
        style.DropDownItems.Add(Choice("实心晶体", _settings.Style == SnowStyle.Crystal, () => SetStyle(SnowStyle.Crystal)));
        style.DropDownItems.Add(Choice("雪粒与碎晶", _settings.Style == SnowStyle.Mixed, () => SetStyle(SnowStyle.Mixed)));
        style.DropDownItems.Add(Choice("细雪与雪花、冰晶 · 16 种", _settings.Style == SnowStyle.HandDrawn, () => SetStyle(SnowStyle.HandDrawn)));
        style.DropDownItems.Add(Choice("纯手绘雪花 · 16 种", _settings.Style == SnowStyle.HandDrawnOnly, () => SetStyle(SnowStyle.HandDrawnOnly)));
        _menu.Items.Add(style);

        var depth = new ToolStripMenuItem("积雪厚度");
        foreach (var option in new[] { ("薄雪 · 6 像素", 6.0), ("自然 · 14 像素", 14.0), ("厚雪 · 24 像素", 24.0) })
        {
            double value = option.Item2;
            depth.DropDownItems.Add(Choice(option.Item1, Near(_settings.SnowDepth, value), () => SetDouble("depth", value)));
        }
        _menu.Items.Add(depth);

        var melt = new ToolStripMenuItem("融化时间");
        foreach (int seconds in new[] { 15, 30, 60 })
            melt.DropDownItems.Add(Choice($"{seconds} 秒", Near(_settings.MeltSeconds, seconds), () => SetDouble("melt", seconds)));
        _menu.Items.Add(melt);

        // 风
        var wind = new ToolStripMenuItem("风力");
        wind.DropDownItems.Add(Choice("无风", Near(_settings.Wind, 0.0), () => SetDouble("wind", 0.0)));
        wind.DropDownItems.Add(Choice("微风", Near(_settings.Wind, 0.6), () => SetDouble("wind", 0.6)));
        wind.DropDownItems.Add(Choice("标准", Near(_settings.Wind, 1.0), () => SetDouble("wind", 1.0)));
        wind.DropDownItems.Add(Choice("大风", Near(_settings.Wind, 1.8), () => SetDouble("wind", 1.8)));
        _menu.Items.Add(wind);
        var direction = new ToolStripMenuItem("风吹向");
        foreach (var option in new[] { ("右 →", 0.0), ("右下 ↘", 45.0), ("下 ↓", 90.0),
            ("左下 ↙", 135.0), ("左 ←", 180.0), ("左上 ↖", 225.0), ("上 ↑", 270.0), ("右上 ↗", 315.0) })
        {
            double angle = option.Item2;
            direction.DropDownItems.Add(Choice(option.Item1, Near(_settings.WindDirection, angle),
                () => SetDouble("direction", angle)));
        }
        _menu.Items.Add(direction);

        _menu.Items.Add(new ToolStripSeparator());

        _menu.Items.Add(Check("停在窗口上沿并堆积", _settings.LandOnWindows, v => SetBool("windows", v)));
        _menu.Items.Add(Check("停在桌面图标名称上", _settings.LandOnIcons, v => SetBool("icons", v)));
        _menu.Items.Add(Check("任务栏与通知区域积雪", _settings.LandOnTaskbar, v => SetBool("taskbar", v)));
        _menu.Items.Add(Check("应用状态栏积雪", _settings.LandOnStatusBars, v => SetBool("statusbars", v)));
        _menu.Items.Add(Check("全屏程序时自动隐藏", _settings.AutoHideFullscreen, v => SetBool("fullscreen", v)));
        _menu.Items.Add(Check("鼠标划过带风（飘雪与积雪）", _settings.MouseInteraction, v => SetBool("mouse", v)));
        _menu.Items.Add(Check("点击附近雪花散开", _settings.ClickBurst, v => SetBool("click", v)));

        _menu.Items.Add(new ToolStripSeparator());

        var fps = new ToolStripMenuItem("帧率");
        fps.DropDownItems.Add(Choice("15 帧 · 最省电", _settings.Fps == 15, () => SetInt("fps", 15)));
        fps.DropDownItems.Add(Choice("24 帧 · 省电", _settings.Fps == 24, () => SetInt("fps", 24)));
        fps.DropDownItems.Add(Choice("30 帧", _settings.Fps == 30, () => SetInt("fps", 30)));
        fps.DropDownItems.Add(Choice("50 帧", _settings.Fps == 50, () => SetInt("fps", 50)));
        fps.DropDownItems.Add(Choice("60 帧 · 顺滑", _settings.Fps == 60, () => SetInt("fps", 60)));
        _menu.Items.Add(fps);

        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem(_overlay.RendererName) { Enabled = false });
        _menu.Items.Add(Check("开机自启", IsStartupEnabled(), SetStartup));
        _menu.Items.Add(new ToolStripMenuItem("打开配置文件", null, (_, _) => OpenConfig()));
        _menu.Items.Add(new ToolStripMenuItem("关于 Snowveil", null, (_, _) => ShowAbout()));
        _menu.Items.Add(new ToolStripMenuItem("退出", null, (_, _) => ExitApp()));
    }

    private static ToolStripMenuItem Choice(string text, bool selected, Action onClick)
    {
        var item = new ToolStripMenuItem(text)
        {
            Checked = selected,
            CheckOnClick = false,
        };
        item.Click += (_, _) => onClick();
        return item;
    }

    private static ToolStripMenuItem Check(string text, bool state, Action<bool> onToggle)
    {
        var item = new ToolStripMenuItem(text)
        {
            Checked = state,
            CheckOnClick = true,
        };
        item.CheckedChanged += (_, _) => onToggle(item.Checked);
        return item;
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.001;

    private void SetInt(string what, int value)
    {
        switch (what)
        {
            case "density": _settings.Density = value; break;
            case "fps": _settings.Fps = value; break;
        }
        if (what == "density") _settings.Preset = SnowPreset.Custom;
        Apply();
    }

    private void SetDouble(string what, double value)
    {
        switch (what)
        {
            case "speed": _settings.Speed = value; break;
            case "flakeSize": _settings.FlakeSize = value; break;
            case "wind": _settings.Wind = value; break;
            case "direction": _settings.WindDirection = value; break;
            case "depth": _settings.SnowDepth = value; break;
            case "melt": _settings.MeltSeconds = value; break;
        }
        if (what is "flakeSize" or "depth" or "melt") _settings.Preset = SnowPreset.Custom;
        Apply();
    }

    private void SetBool(string what, bool value)
    {
        switch (what)
        {
            case "mouse": _settings.MouseInteraction = value; break;
            case "click": _settings.ClickBurst = value; break;
            case "windows": _settings.LandOnWindows = value; break;
            case "icons": _settings.LandOnIcons = value; break;
            case "taskbar": _settings.LandOnTaskbar = value; break;
            case "statusbars": _settings.LandOnStatusBars = value; break;
            case "fullscreen": _settings.AutoHideFullscreen = value; break;
        }
        Apply();
    }

    private void SetStyle(SnowStyle style)
    {
        _settings.Style = style;
        _settings.Preset = SnowPreset.Custom;
        Apply();
    }

    private void Apply()
    {
        _field.Settings = _settings.Clone();
        _overlay.ApplySettings();
        SaveSettings();
        // 菜单会在 Closed 里重建，这里不碰 Items，避免在点击回调中清空集合
    }

    /// <summary>保存配置；写不进去要让人看见，不能默默丢设置。</summary>
    private void SaveSettings()
    {
        if (_settings.Save()) return;
        if (_saveFailureNotified) return;
        _saveFailureNotified = true;
        _tray.ShowBalloonTip(6000, "设置没能保存",
            "配置写不进程序目录，也写不进用户目录，重启后会回到上次保存的参数。\n"
            + SnowSettings.LastSaveError,
            ToolTipIcon.Warning);
    }

    private void OpenConfig()
    {
        try
        {
            if (!File.Exists(SnowSettings.ActiveConfigPath)) SaveSettings();
            Process.Start(new ProcessStartInfo
            {
                FileName = SnowSettings.ActiveConfigPath,
                UseShellExecute = true,
            });
        }
        catch { }
    }

    internal void ShowSettings()
    {
        if (_settingsWindow is { IsDisposed: false })
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(_settings, next =>
        {
            _settings.FlakeSize = next.FlakeSize;
            _settings.MeltSeconds = next.MeltSeconds;
            _settings.SnowDepth = next.SnowDepth;
            _settings.Density = next.Density;
            _settings.Speed = next.Speed;
            _settings.Style = next.Style;
            _settings.MouseInteraction = next.MouseInteraction;
            _settings.ClickBurst = next.ClickBurst;
            _settings.SnowballPlay = next.SnowballPlay;
            _settings.SnowballMaxSize = next.SnowballMaxSize;
            _settings.ArtworkResolution = next.ArtworkResolution;
            _settings.VariableSnowfall = next.VariableSnowfall;
            _settings.SnowfallMinimum = next.SnowfallMinimum;
            _settings.SnowfallMaximum = next.SnowfallMaximum;
            _settings.Preset = next.Preset;
            _settings.ShapeMixPercent = next.ShapeMixPercent;
            _settings.FallRandomness = next.FallRandomness;
            _settings.DepositRate = next.DepositRate;
            _settings.MouseWindStrength = next.MouseWindStrength;
            _settings.MouseWindRadius = next.MouseWindRadius;
            _settings.MouseWindDuration = next.MouseWindDuration;
            _settings.FreeDriftMode = next.FreeDriftMode;
            _settings.FreeDriftSides = next.FreeDriftSides;
            _settings.Wind = next.Wind;
            _settings.WindDirection = next.WindDirection;
            _settings.LandOnWindows = next.LandOnWindows;
            _settings.LandOnIcons = next.LandOnIcons;
            _settings.LandOnTaskbar = next.LandOnTaskbar;
            _settings.LandOnStatusBars = next.LandOnStatusBars;
            _settings.AutoHideFullscreen = next.AutoHideFullscreen;
            Apply();
        }, (strength, direction) =>
        {
            _settings.Wind = strength;
            _settings.WindDirection = direction;
            Apply();
        });
        _settingsWindow.Show();
    }

    private void ShowAbout()
    {
        MessageBox.Show(
            "Snowveil · 桌面下雪\n\n" +
            "雪花从屏幕上方落下，撞到窗口、任务栏上沿会停在顶部堆起来，\n" +
            "被窗口挡住不会落进窗口内部。停留约 60 秒后融化。\n\n" +
            "托盘菜单里可以调数量、速度、大小、风力、帧率。\n" +
            "Ctrl+Alt+F9 显示/隐藏，Ctrl+Alt+F10 退出。",
            "Snowveil",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _tray.Visible = false;
        _overlay.Close();
        ExitThread();
    }

    // ───────────────────────── 开机自启 ─────────────────────────

    private static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(RunValueName) is string v && v.Length > 0;
        }
        catch { return false; }
    }

    private void SetStartup(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            if (key == null) return;

            if (enable)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe)) return;
                key.SetValue(RunValueName, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(RunValueName, false);
            }
            _settings.StartWithWindows = enable;
            SaveSettings();
        }
        catch { }
    }

    // ───────────────────────── 托盘图标 ─────────────────────────

    private static Icon CreateTrayIcon() => IconArtwork.Load(tray: true,
        size: Math.Max(16, SystemInformation.SmallIconSize.Width));

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _settingsWindow?.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            _trayIcon.Dispose();
            _menu.Dispose();
            _overlay.Dispose();
            _field.Dispose();
        }
        base.Dispose(disposing);
    }
}
