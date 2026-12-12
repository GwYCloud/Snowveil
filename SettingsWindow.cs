namespace ZenSnow;

internal sealed class SettingsWindow : Form
{
    private readonly Action<SnowSettings> _apply;
    private readonly SnowSettings _source;
    private readonly NumericUpDown _size, _life, _height, _density, _speed, _wind, _direction;
    private readonly NumericUpDown _shapeMix, _randomness, _depositRate, _mouseStrength, _mouseRadius, _mouseDuration;
    private readonly NumericUpDown _resolution, _snowMin, _snowMax, _ballMax;
    private readonly CheckBox _variableSnow, _snowball;
    private readonly CheckBox _windows, _icons, _taskbar, _statusBars, _fullscreen, _mouse, _click;
    private readonly CheckBox _freeDrift, _freeLeft, _freeTop, _freeRight, _freeBottom;
    private readonly ComboBox _style, _preset;
    private readonly Label _status;
    private readonly WindCompass _compass;
    private readonly Action<double, double>? _applyWind;
    private readonly System.Windows.Forms.Timer _windTimer = new() { Interval = 150 };
    private readonly Icon _windowIcon = IconArtwork.Load();
    private readonly ToolTip _tips = new() { AutoPopDelay = 8000 };
    private readonly WinterScrollPanel _settingsPage, _guidePage;
    private readonly Button _settingsTab, _guideTab;
    private readonly TableLayoutPanel _root;
    private readonly Control _footer;
    private readonly Button _save;
    private bool _syncingPreset;
    private bool _angleStepPending;
    private float _layoutScale = 1;

    public SettingsWindow(SnowSettings settings, Action<SnowSettings> apply,
        Action<double, double>? applyWind = null)
    {
        _source = settings;
        _apply = apply;
        _applyWind = applyWind;
        Icon = _windowIcon;
        Text = $"Snowveil {typeof(SettingsWindow).Assembly.GetName().Version?.ToString(2)} · 设置";
        // Build all geometry in 96-DPI units before allowing the first scaling
        // pass. Setting Font earlier otherwise scales an empty form and leaves
        // subsequently added rows unscaled on a 150% desktop.
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(960, 820);
        MinimumSize = new Size(850, 740);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        BackColor = WinterPalette.Background;
        ForeColor = WinterPalette.Text;
        DoubleBuffered = true;
        SuspendLayout();
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            BackColor = WinterPalette.Background, Margin = Padding.Empty,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));
        _root = root;
        Controls.Add(root);
        root.Controls.Add(new WinterHero { Dock = DockStyle.Fill, Margin = Padding.Empty }, 0, 0);

        var navigation = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(24, 3, 0, 3),
            Margin = Padding.Empty, WrapContents = false,
        };
        _settingsTab = PageButton("效果设置");
        _guideTab = PageButton("介绍与用法");
        navigation.Controls.Add(_settingsTab);
        navigation.Controls.Add(_guideTab);
        root.Controls.Add(navigation, 0, 1);
        var pages = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        root.Controls.Add(pages, 0, 2);
        var scroll = new WinterScrollPanel
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, AccessibleName = "效果设置页面",
        };
        _settingsPage = scroll;
        _guidePage = new WinterScrollPanel
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, Visible = false, AccessibleName = "介绍与用法页面",
        };
        _guidePage.SetContent(new SettingsGuideContent());
        pages.Controls.Add(_guidePage);
        pages.Controls.Add(scroll);
        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 5,
            Padding = new Padding(24, 8, 24, 6), Margin = Padding.Empty,
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < 5; row++) body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        scroll.SetContent(body);
        var snow = new WinterCard("飘雪与积雪", "调整雪花形态、动态雪量与积雪。最大高度还受接雪面的宽度和自然坡度影响。")
        { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 12) };
        body.Controls.Add(snow, 0, 2);
        var snowGrid = CreateNumberGrid();
        _density = AddNumber(snowGrid, 0, "飘雪数量", "片 · 屏幕中的雪花数量", 20, 1200, 20, 0, settings.Density);
        _size = AddNumber(snowGrid, 1, "雪花大小（倍）", "倍 · 原始雪花尺寸的倍率", 0.4m, 5, 0.05m, 2, settings.FlakeSize);
        _speed = AddNumber(snowGrid, 2, "下落速度（倍）", "倍 · 控制雪花的下落速度", 0.2m, 4, 0.1m, 2, settings.Speed);
        _life = AddNumber(snowGrid, 3, "积雪完全消失时间（秒）", "秒 · 从落稳到完全融化", 1, 3600, 5, 0, settings.MeltSeconds);
        _height = AddNumber(snowGrid, 4, "雪堆最大高度（像素）", "像素 · 超过后从边缘渐渐滑落", 1, 120, 1, 0, settings.SnowDepth);
        _style = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill,
            AccessibleName = "落雪形态", FlatStyle = FlatStyle.Flat,
            BackColor = WinterPalette.Input, ForeColor = WinterPalette.Text,
            Margin = new Padding(0, 14, 0, 8),
        };
        _style.Items.AddRange(new object[] { "细小雪粒", "实心晶体", "雪粒与碎晶", "细雪与雪花、冰晶（16 种）", "纯手绘雪花（16 种）" });
        _style.SelectedIndex = Math.Clamp((int)settings.Style, 0, _style.Items.Count - 1);
        _tips.SetToolTip(_style, "保留约 65% 细雪，混入约 35% 的十种雪花与六种冰蓝叶片、冰羽、薄冰；不改变积雪量。");
        AddCombo(snowGrid, 5, "落雪形态", "雪粒、晶体与 16 种手绘形态", _style);
        snow.Content.Controls.Add(snowGrid);

        var windCard = new WinterCard("风设置", "自然风同时影响飘雪与脱落积雪，风力和风向即时保存。")
        { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 12) };
        body.Controls.Add(windCard, 0, 3);
        var windLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2,
        };
        windLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var windGrid = CreateNumberGrid();
        _wind = AddNumber(windGrid, 0, "风力（倍）", "0 为无风", 0, 4, 0.1m, 1, settings.Wind);
        _direction = AddNumber(windGrid, 1, "风吹向（°，0右 / 90下 / 180左 / 270上）",
            "° · 风吹去的方向；滚轮按 15° 递进", 0, 360, 15, 0, settings.WindDirection, "风吹向");
        _compass = new WindCompass
        {
            Dock = DockStyle.Top, MinimumSize = new Size(0, 106), MaximumSize = new Size(240, 106),
            Direction = settings.WindDirection, Strength = settings.Wind, Margin = new Padding(0, 2, 0, 0),
        };
        windLayout.Controls.Add(windGrid, 0, 0);
        windLayout.Controls.Add(_compass, 0, 1);
        windCard.Content.Controls.Add(windLayout);
        _tips.SetToolTip(_compass, "箭头指向风吹去的方向：0° 右，90° 下，180° 左，270° 上。");

        var interaction = new WinterCard("鼠标与显示", "在可见雪堆上按住右键滚动搓雪，松开抛出。自由模式停用搓雪球。")
        { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 12) };
        body.Controls.Add(interaction, 0, 1);
        var interactions = CreateCheckGrid(1);
        _mouse = AddCheck(interactions, 0, 0, "鼠标带风 · 上下、左右与斜向",
            settings.MouseInteraction, "鼠标划过带风（影响飘雪和积雪，划得越快风越大）");
        _click = AddCheck(interactions, 0, 1, "点击吹散附近的雪", settings.ClickBurst, "点击爆散");
        _fullscreen = AddCheck(interactions, 0, 2, "全屏游戏 / 视频时自动隐藏",
            settings.AutoHideFullscreen, "全屏游戏 / 视频时自动隐藏");
        _snowball = AddCheck(interactions, 0, 3, "鼠标搓雪球 · 雪堆上按住右键滚动", settings.SnowballPlay, "鼠标搓雪球");
        var ballGrid = CreateNumberGrid();
        _ballMax = AddNumber(ballGrid, 0, "雪球最大尺寸（像素）", "直径 · 越大需要收集越多积雪", 20, 240, 5, 0, settings.SnowballMaxSize);
        interactions.Controls.Add(ballGrid, 0, 4);
        interaction.Content.Controls.Add(interactions);

        var land = new WinterCard("接雪位置", "选择接雪的位置。图标名称上的雪不会挡住继续下落的雪花。")
        { Dock = DockStyle.Fill, Margin = Padding.Empty };
        body.Controls.Add(land, 0, 4);
        var landGrid = CreateCheckGrid(1);
        _windows = AddCheck(landGrid, 0, 0, "窗口上沿", settings.LandOnWindows, "雪落在窗口上沿并堆积");
        _icons = AddCheck(landGrid, 0, 1, "桌面图标名称 · 飘雪可穿过", settings.LandOnIcons, "桌面图标名称挂雪（飘雪可穿过）");
        _taskbar = AddCheck(landGrid, 0, 2, "任务栏、时钟与通知区域", settings.LandOnTaskbar,
            "任务栏、时钟与通知区域接雪");
        _tips.SetToolTip(_taskbar, "雪花穿过任务栏与图标；积雪会留在任务栏、时钟和通知区域。");
        _statusBars = AddCheck(landGrid, 0, 3, "应用的标准状态栏", settings.LandOnStatusBars, "应用的标准状态栏接雪");
        land.Content.Controls.Add(landGrid);

        var advanced = new WinterCard("效果预设", "从省电到暴雪选择效果。自由飘雪取消积雪，雪花持续漂移并在边缘反弹。")
        { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 12) };
        body.Controls.Add(advanced, 0, 0);
        var advancedGrid = CreateNumberGrid();
        _preset = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill,
            AccessibleName = "性能与效果预设", FlatStyle = FlatStyle.Flat,
            BackColor = WinterPalette.Input, ForeColor = WinterPalette.Text,
            Margin = new Padding(0, 14, 0, 8),
        };
        _preset.Items.AddRange(new object[] { "自定义", "省电", "均衡", "丰雪", "暴雪" });
        _preset.SelectedIndex = Math.Clamp((int)settings.Preset, 0, _preset.Items.Count - 1);
        advancedGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 57));
        advancedGrid.Controls.Add(new Label
        {
            Text = "性能与效果预设", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 5, 4, 5),
        }, 0, 0);
        advancedGrid.Controls.Add(_preset, 1, 0);
        _shapeMix = AddNumber(snowGrid, 6, "手绘形态占比（%）", "混合手绘形态时生效，纯手绘始终为 100%", 0, 100, 1, 0, settings.ShapeMixPercent);
        _randomness = AddNumber(snowGrid, 7, "下落随机度", "0–1 · 风场与垂直下落的差异", 0, 1, 0.05m, 2, settings.FallRandomness);
        _depositRate = AddNumber(snowGrid, 8, "每片积雪贡献", "倍 · 控制雪堆增长速度", 0.2m, 1.6m, 0.05m, 2, settings.DepositRate);
        _resolution = AddNumber(snowGrid, 9, "手绘雪花分辨率（%）", "25–100 · 降低采样开销，保持雪花显示尺寸", 25, 100, 5, 0, settings.ArtworkResolution);
        snowGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        _variableSnow = AddCheck(snowGrid, 0, 10, "飘雪数量随机度 · 随时间平滑变化", settings.VariableSnowfall, "飘雪数量随机度");
        snowGrid.SetColumnSpan(_variableSnow, 2);
        _snowMin = AddNumber(snowGrid, 11, "最小飘雪数量", "动态雪量下限 · 启用后代替固定数量", 20, 1200, 20, 0, settings.SnowfallMinimum);
        _snowMax = AddNumber(snowGrid, 12, "最大飘雪数量", "动态雪量上限 · 约每 12–28 秒渐变一次", 20, 1200, 20, 0, settings.SnowfallMaximum);
        var windStack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Margin = Padding.Empty };
        windStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        windCard.Content.Controls.Remove(windLayout);
        windStack.Controls.Add(new Label { Text = "自然风", AutoSize = true, ForeColor = WinterPalette.Accent });
        windStack.Controls.Add(windLayout);
        windStack.Controls.Add(new Label { Text = "鼠标风", AutoSize = true, ForeColor = WinterPalette.Accent, Margin = new Padding(0, 12, 0, 4) });
        var mouseWindGrid = CreateNumberGrid();
        _mouseStrength = AddNumber(mouseWindGrid, 0, "鼠标风力强度", "倍 · 划动对雪花的推力", 0, 3, 0.1m, 1, settings.MouseWindStrength);
        _mouseRadius = AddNumber(mouseWindGrid, 1, "鼠标风影响半径", "倍 · 鼠标风覆盖范围", 0.5m, 2, 0.05m, 2, settings.MouseWindRadius);
        _mouseDuration = AddNumber(mouseWindGrid, 2, "鼠标风残留时间", "倍 · 风痕消散速度", 0.3m, 2, 0.05m, 2, settings.MouseWindDuration);
        windStack.Controls.Add(mouseWindGrid);
        windCard.Content.Controls.Add(windStack);
        advancedGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 57));
        _freeDrift = AddCheck(advancedGrid, 0, 1, "自由飘雪模式 · 取消重力、边缘反弹", settings.FreeDriftMode,
            "自由飘雪模式");
        advancedGrid.SetColumnSpan(_freeDrift, 2);
        advancedGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 57));
        var freeSides = CreateCheckGrid(4);
        _freeLeft = AddCheck(freeSides, 0, 0, "左", (settings.FreeDriftSides & 1) != 0, "自由飘雪左侧");
        _freeTop = AddCheck(freeSides, 1, 0, "上", (settings.FreeDriftSides & 2) != 0, "自由飘雪上侧");
        _freeRight = AddCheck(freeSides, 2, 0, "右", (settings.FreeDriftSides & 4) != 0, "自由飘雪右侧");
        _freeBottom = AddCheck(freeSides, 3, 0, "下", (settings.FreeDriftSides & 8) != 0, "自由飘雪下侧");
        advancedGrid.Controls.Add(new Label
        {
            Text = "自由飘雪发射边（可多选）", Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 5, 4, 5),
        }, 0, 2);
        advancedGrid.Controls.Add(freeSides, 1, 2);
        advanced.Content.Controls.Add(advancedGrid);
        void RefreshEnabled()
        {
            mouseWindGrid.Enabled = _mouse.Checked || _click.Checked;
            _snowMin.Enabled = _snowMax.Enabled = _variableSnow.Checked;
            _density.Enabled = !_variableSnow.Checked;
            _snowball.Enabled = !_freeDrift.Checked;
            _ballMax.Enabled = !_freeDrift.Checked && _snowball.Checked;
            freeSides.Enabled = _freeDrift.Checked;
        }
        foreach (var check in new[] { _mouse, _click, _variableSnow, _snowball, _freeDrift })
            check.CheckedChanged += (_, _) => RefreshEnabled();
        RefreshEnabled();

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            Padding = new Padding(28, 16, 28, 16), Margin = Padding.Empty,
            BackColor = WinterPalette.Footer,
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
        _status = new Label
        {
            Text = "风向与风力即时保存。\n其他修改，请点击「应用并保存」。",
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = WinterPalette.Muted, AutoEllipsis = true, Margin = new Padding(0, 0, 18, 0),
            AccessibleName = "保存状态",
        };
        var save = new Button
        {
            Text = "应用并保存", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat,
            BackColor = WinterPalette.Accent, ForeColor = WinterPalette.Background,
            Font = new Font(Font, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0, 3, 0, 3),
        };
        save.FlatAppearance.BorderSize = 0;
        save.FlatAppearance.MouseOverBackColor = Color.FromArgb(191, 239, 244);
        save.FlatAppearance.MouseDownBackColor = Color.FromArgb(126, 199, 212);
        save.Click += (_, _) => ApplyValues();
        footer.Controls.Add(_status, 0, 0);
        footer.Controls.Add(save, 1, 0);
        _footer = footer;
        _save = save;
        root.Controls.Add(footer, 0, 3);
        AcceptButton = save;
        _settingsTab.Click += (_, _) => ShowGuide(false);
        _guideTab.Click += (_, _) => ShowGuide(true);
        ShowGuide(false);
        _windTimer.Tick += (_, _) => ApplyWindPreview();
        _preset.SelectedIndexChanged += (_, _) =>
        {
            if (_preset.SelectedIndex <= 0) return;
            _syncingPreset = true;
            try { SetPresetDraft(SnowSettings.ForPreset((SnowPreset)_preset.SelectedIndex)); }
            finally { _syncingPreset = false; }
        };
        foreach (var input in new Control[]
        {
            _size, _life, _height, _density, _style, _shapeMix, _depositRate,
        })
        {
            input.TextChanged += (_, _) => MarkManualEdit(input);
            if (input is NumericUpDown number) number.ValueChanged += (_, _) => MarkManualEdit(number);
            if (input is ComboBox combo) combo.SelectedIndexChanged += (_, _) => MarkManualEdit(combo);
            if (input is CheckBox check) check.CheckedChanged += (_, _) => MarkManualEdit(check);
        }
        _direction.MouseDown += (_, _) => _angleStepPending = true;
        _direction.MouseWheel += (_, _) => _angleStepPending = true;
        _direction.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown)
                _angleStepPending = true;
        };
        _direction.ValueChanged += (_, _) =>
        {
            if (!_angleStepPending) return;
            _angleStepPending = false;
            var snapped = Math.Clamp(Math.Round((double)_direction.Value / 15.0) * 15.0, 0, 360);
            if ((double)_direction.Value != snapped) _direction.Value = (decimal)snapped;
        };
        foreach (var input in new[] { _wind, _direction })
        {
            input.ValueChanged += (_, _) => ScheduleWindPreview();
            input.TextChanged += (_, _) => ScheduleWindPreview();
        }
        ResumeLayout(true);
    }

    private static Button PageButton(string text)
    {
        var button = new Button
        {
            Text = text, AccessibleName = text, Size = new Size(142, 36),
            FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 10, 0), BackColor = WinterPalette.Card,
            ForeColor = WinterPalette.Text,
        };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    internal bool GuideSelected { get; private set; }

    internal void ShowGuide(bool value)
    {
        // Keep both pages alive: changing pages never submits or discards edits.
        GuideSelected = value;
        _settingsPage.Visible = !value;
        _guidePage.Visible = value;
        if (value) _guidePage.BringToFront(); else _settingsPage.BringToFront();
        _footer.Visible = !value;
        _root.RowStyles[3].Height = value ? 0 : 84 * _layoutScale;
        AcceptButton = value ? null : _save;
        _settingsTab.BackColor = value ? WinterPalette.Card : WinterPalette.Accent;
        _settingsTab.ForeColor = value ? WinterPalette.Text : WinterPalette.Background;
        _guideTab.BackColor = value ? WinterPalette.Accent : WinterPalette.Card;
        _guideTab.ForeColor = value ? WinterPalette.Background : WinterPalette.Text;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // Construct the layout at 96 DPI, then scale once after the window is
        // assigned to a monitor. Avoid an early Font-triggered scaling pass.
        float factor = DeviceDpi / 96f;
        if (factor != 1) Scale(new SizeF(factor, factor));
        _layoutScale = factor;
        var area = Screen.FromControl(this).WorkingArea;
        Size = new Size(Math.Min(Width, area.Width - 40), Math.Min(Height, area.Height - 40));
        CenterToScreen();
    }

    private static TableLayoutPanel CreateNumberGrid()
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        return grid;
    }

    private static TableLayoutPanel CreateCheckGrid(int columns)
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = columns, Margin = Padding.Empty };
        for (int i = 0; i < columns; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
        return grid;
    }

    private NumericUpDown AddNumber(TableLayoutPanel grid, int row, string name, string hint,
        decimal min, decimal max, decimal step, int decimals, double value, string? displayName = null)
    {
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 57));
        var labels = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 5, 4, 5),
        };
        labels.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        labels.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        labels.Controls.Add(new Label
        {
            Text = displayName ?? name, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font.FontFamily, 9.25f), AutoEllipsis = true, Margin = Padding.Empty,
        }, 0, 0);
        labels.Controls.Add(new Label
        {
            Text = hint, Dock = DockStyle.Fill, ForeColor = WinterPalette.Muted,
            Font = new Font(Font.FontFamily, 8), AutoEllipsis = true, Margin = Padding.Empty,
        }, 0, 1);
        grid.Controls.Add(labels, 0, row);
        var input = new NumericUpDown
        {
            Minimum = min, Maximum = max, Increment = step, DecimalPlaces = decimals,
            Value = Math.Clamp((decimal)value, min, max), Dock = DockStyle.Fill,
            AccessibleName = name, Margin = new Padding(0, 14, 0, 8),
            BackColor = WinterPalette.Input, ForeColor = WinterPalette.Text,
            BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center,
            Font = new Font("Segoe UI", 11),
        };
        _tips.SetToolTip(labels, name + "\n" + hint);
        _tips.SetToolTip(input, $"{name}：{min}–{max}");
        grid.Controls.Add(input, 1, row);
        return input;
    }

    private static void AddCombo(TableLayoutPanel grid, int row, string name, string hint, ComboBox input)
    {
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 57));
        var labels = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 5, 4, 5),
        };
        labels.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        labels.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        labels.Controls.Add(new Label
        {
            Text = name, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Microsoft YaHei UI", 9.25f), AutoEllipsis = true, Margin = Padding.Empty,
        }, 0, 0);
        labels.Controls.Add(new Label
        {
            Text = hint, Dock = DockStyle.Fill, ForeColor = WinterPalette.Muted,
            Font = new Font("Microsoft YaHei UI", 8), AutoEllipsis = true, Margin = Padding.Empty,
        }, 0, 1);
        grid.Controls.Add(labels, 0, row);
        grid.Controls.Add(input, 1, row);
    }

    private static CheckBox AddCheck(TableLayoutPanel grid, int column, int row, string text, bool value, string name)
    {
        var check = new CheckBox
        {
            Text = text, Checked = value, AutoSize = true, Dock = DockStyle.Fill,
            AccessibleName = name, ForeColor = WinterPalette.Text,
            Margin = new Padding(0, 5, 8, 5), Padding = new Padding(0, 3, 0, 3),
            Cursor = Cursors.Hand, UseVisualStyleBackColor = false,
        };
        grid.Controls.Add(check, column, row);
        return check;
    }

    private void ScheduleWindPreview()
    {
        if (_applyWind == null) return;
        _windTimer.Stop();
        _windTimer.Start();
    }

    private void MarkManualEdit(Control source)
    {
        if (_syncingPreset || ReferenceEquals(source, _preset) || _preset.SelectedIndex <= 0) return;
        _preset.SelectedIndex = 0;
    }

    internal void ApplyWindPreview()
    {
        _windTimer.Stop();
        if (_applyWind == null) return;
        if (!decimal.TryParse(_wind.Text, out var strength)
            || !decimal.TryParse(_direction.Text, out var direction)
            || strength < _wind.Minimum || strength > _wind.Maximum
            || direction < _direction.Minimum || direction > _direction.Maximum) return;
        _compass.Direction = (double)direction;
        _compass.Strength = (double)strength;
        _compass.Invalidate();
        _applyWind((double)strength, (double)direction);
        _status.Text = strength == 0 ? "已保存：当前无风。\n调整风力后，风向才会影响雪花。"
            : $"风吹向 {direction:0}° · 风力 {strength:0.0} 倍，已保存。\n其他修改仍需点击「应用并保存」。";
    }

    internal void ApplyValues()
    {
        _windTimer.Stop();
        ValidateChildren();
        var next = _source.Clone();
        next.FlakeSize = (double)_size.Value;
        next.MeltSeconds = (double)_life.Value;
        next.SnowDepth = (double)_height.Value;
        next.Density = (int)_density.Value;
        next.Speed = (double)_speed.Value;
        next.Style = (SnowStyle)_style.SelectedIndex;
        next.Wind = (double)_wind.Value;
        next.WindDirection = (double)_direction.Value;
        next.LandOnWindows = _windows.Checked;
        next.LandOnIcons = _icons.Checked;
        next.LandOnTaskbar = _taskbar.Checked;
        next.LandOnStatusBars = _statusBars.Checked;
        next.AutoHideFullscreen = _fullscreen.Checked;
        next.MouseInteraction = _mouse.Checked;
        next.ClickBurst = _click.Checked;
        next.SnowballPlay = _snowball.Checked;
        next.SnowballMaxSize = (double)_ballMax.Value;
        next.ArtworkResolution = (int)_resolution.Value;
        next.VariableSnowfall = _variableSnow.Checked;
        next.SnowfallMinimum = (int)_snowMin.Value;
        next.SnowfallMaximum = Math.Max(next.SnowfallMinimum, (int)_snowMax.Value);
        _snowMax.Value = next.SnowfallMaximum;
        next.Preset = (SnowPreset)Math.Clamp(_preset.SelectedIndex, 0, 4);
        next.ShapeMixPercent = (double)_shapeMix.Value;
        next.FallRandomness = (double)_randomness.Value;
        next.DepositRate = (double)_depositRate.Value;
        next.MouseWindStrength = (double)_mouseStrength.Value;
        next.MouseWindRadius = (double)_mouseRadius.Value;
        next.MouseWindDuration = (double)_mouseDuration.Value;
        next.FreeDriftMode = _freeDrift.Checked;
        next.FreeDriftSides = (_freeLeft.Checked ? 1 : 0)
            | (_freeTop.Checked ? 2 : 0)
            | (_freeRight.Checked ? 4 : 0)
            | (_freeBottom.Checked ? 8 : 0);
        if (next.FreeDriftSides == 0) next.FreeDriftSides = 15;
        _compass.Direction = next.WindDirection;
        _compass.Strength = next.Wind;
        _compass.Invalidate();
        _apply(next);
        _status.Text = SnowSettings.LastSaveError is { } saveError
            ? $"设置已生效，但没能写入配置文件：\n{saveError}\n下次启动会回到上次保存的参数。"
            : "已应用并保存。\n所有设置已生效。";
    }

    private void SetPresetDraft(SnowSettings preset)
    {
        _density.Value = preset.Density;
        _size.Value = (decimal)preset.FlakeSize;
        _life.Value = (decimal)preset.MeltSeconds;
        _height.Value = (decimal)preset.SnowDepth;
        _style.SelectedIndex = (int)preset.Style;
        _shapeMix.Value = (decimal)preset.ShapeMixPercent;
        _depositRate.Value = (decimal)preset.DepositRate;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _windTimer.Dispose(); _tips.Dispose(); _windowIcon.Dispose(); }
        base.Dispose(disposing);
    }
}
