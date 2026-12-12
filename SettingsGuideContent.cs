using System.Drawing.Drawing2D;

namespace ZenSnow;

// Text and artwork are local and static. Opening this page changes no settings.
internal sealed class SettingsGuideContent : Panel
{
    private readonly List<GuideSection> _sections = new();
    private readonly IceFormTile[] _tiles;

    internal SettingsGuideContent()
    {
        BackColor = WinterPalette.Background;
        AccessibleName = "Snowveil 介绍与用法";
        AddSection("Snowveil · 桌面下雪",
            "在桌面与窗口周围显示飘雪，雪可以在窗沿、桌面图标名称和屏幕底部积起，逐渐融化，过高时从两侧滑落。拖动窗口、鼠标带风和点击吹散会改变雪的运动。雪层不会阻挡正常点击。");
        AddSection("开始使用",
            "启动后通过右下角托盘的雪图标控制。右键打开菜单，选择「自定义下雪…」进入设置；双击托盘图标显示或隐藏雪花。关闭设置窗口后，飘雪仍在运行；退出程序请使用托盘的「退出」。\n快捷键：Ctrl + Alt + F9 显示 / 隐藏；Ctrl + Alt + F10 退出。");
        AddSection("调整与保存",
            "「效果设置」可调整数量、大小、速度、积雪融化时间和雪堆最大高度；「高级自定义」提供四档预设、手绘形态占比、下落随机度、单片积雪贡献和鼠标风参数。风力与风吹向修改后即时保存；其余项目点击「应用并保存」才生效。切换介绍页会保留尚未提交的编辑。\n风吹向按屏幕方向：0° 向右，90° 向下，180° 向左，270° 向上；滚轮按 15° 递进，手动输入仍可使用任意角度。风力为 0 时不受全局风影响。风同时影响新雪和脱落积雪。");
        AddSection("互动、接雪与显示",
            "开启「鼠标带风」后，上下、左右和斜向划动都会带动附近的雪；开启「点击吹散」后，点击会吹散附近雪粒。慢拖窗口可以带着积雪移动，快拖时部分雪会因惯性甩落。\n「接雪位置」可分别开关。图标名称、任务栏和任务栏图标允许雪穿过并留下少量积雪；约一半新雪也会穿过普通窗口，让下层继续接雪。时钟、通知区域和标准状态栏按可见边缘接雪，自绘界面可能不支持。\n开启全屏自动隐藏后，全屏游戏或视频期间暂停显示，退出全屏后恢复。未见飘雪时可先检查显示开关、全屏状态和落雪形态；降低雪量或托盘中的帧率可以减少资源占用。");
        AddSection("雪花与冰晶 · 16 种形态",
            "在「落雪形态」中选择「细雪与雪花、冰晶（16 种）」并应用，再用「手绘形态占比」控制图案比例；选择「纯手绘雪花（16 种）」则全部使用手绘图案。每片形态稳定。前十种为白色雪花，后六种为浅冰蓝叶片与冰晶。图案仅改变空中的外观，落稳后汇成连续雪带，不额外增加积雪量。下方图示为放大预览。");
        AddSection("自由飘雪模式",
            "开启后雪花不再受重力影响，从勾选的二面、三面或四面进入，在屏幕边缘和窗口边缘反弹并持续乱飘。雪花可穿过桌面图标名称、任务栏和任务栏图标，所有位置停止堆积。动态风场会缓慢改变方向和强度，避免雪花长时间停在同一区域。适合配合「纯手绘雪花」和较大的雪花尺寸使用。");
        _tiles = Enumerable.Range(0, SnowflakeArtwork.Count).Select(i => new IceFormTile(i)).ToArray();
        Controls.AddRange(_tiles);
    }

    private void AddSection(string title, string text)
    {
        var section = new GuideSection(title, text);
        _sections.Add(section);
        Controls.Add(section);
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        int width = proposedSize.Width > 0 ? proposedSize.Width : Math.Max(500, Width);
        return new Size(width, Arrange(width, apply: false));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_tiles != null) Arrange(Width, apply: true);
    }

    private int Arrange(int width, bool apply)
    {
        float scale = DeviceDpi / 96f;
        int pad = (int)(24 * scale), gap = (int)(12 * scale), y = (int)(8 * scale);
        int inner = Math.Max(1, width - pad * 2);
        foreach (var section in _sections)
        {
            int height = section.GetPreferredSize(new Size(inner, 0)).Height;
            if (apply) section.SetBounds(pad, y, inner, height);
            y += height + gap;
        }
        int columns = inner >= 680 * scale ? 4 : 3;
        int tileWidth = Math.Max(1, (inner - gap * (columns - 1)) / columns);
        int tileHeight = (int)(174 * scale);
        for (int i = 0; i < _tiles.Length; i++)
            if (apply) _tiles[i].SetBounds(pad + i % columns * (tileWidth + gap),
                y + i / columns * (tileHeight + gap), tileWidth, tileHeight);
        return y + ((_tiles.Length + columns - 1) / columns) * (tileHeight + gap) + pad;
    }

    private sealed class GuideSection : Panel
    {
        private readonly Label _heading, _body;
        internal GuideSection(string title, string text)
        {
            DoubleBuffered = true;
            BackColor = WinterPalette.Card;
            _heading = new Label
            {
                Text = title, ForeColor = WinterPalette.Accent,
                Font = new Font("Microsoft YaHei UI", 11, FontStyle.Bold),
            };
            _body = new Label { Text = text, ForeColor = WinterPalette.Text };
            Controls.Add(_heading);
            Controls.Add(_body);
        }
        public override Size GetPreferredSize(Size proposedSize)
        {
            int pad = (int)(18 * DeviceDpi / 96f);
            int width = Math.Max(1, proposedSize.Width - 2 * pad);
            int titleHeight = TextRenderer.MeasureText(_heading.Text, _heading.Font,
                new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
            int bodyHeight = TextRenderer.MeasureText(_body.Text, _body.Font,
                new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
            return new Size(proposedSize.Width, titleHeight + bodyHeight + pad * 2 + pad / 2);
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_heading == null) return;
            int pad = (int)(18 * DeviceDpi / 96f);
            int width = Math.Max(1, Width - pad * 2);
            int titleHeight = TextRenderer.MeasureText(_heading.Text, _heading.Font,
                new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
            _heading.SetBounds(pad, pad, width, titleHeight + 2);
            _body.SetBounds(pad, pad + titleHeight + pad / 2, width,
                Math.Max(1, Height - pad * 2 - titleHeight - pad / 2));
        }
    }
}

internal sealed class IceFormTile : Control
{
    private readonly int _design;
    private readonly Bitmap _preview;
    internal static readonly string[] Descriptions =
    {
        "六向主枝与成对分叉", "细密的羽状针枝", "宽叶状的六向冰晶", "细长冰针与短叉",
        "中空六角环与短枝", "尖角组成的实心星冠", "双层六角环与放射骨架", "带细小侧枝的蕨状晶体",
        "圆润的六瓣冰晶", "大小交错的菱形晶簇", "细长、弯曲的单片柳叶", "扇形叶缘与中央缺口",
        "五裂尖角与细长叶柄", "不对称羽轴与分离羽枝", "带斜向晶面的不规则冰片", "成对冰芽沿细枝生长",
    };

    internal IceFormTile(int design)
    {
        _design = design;
        _preview = SnowflakeArtwork.CreatePreview(96, design);
        DoubleBuffered = true;
        ResizeRedraw = true;
        AccessibleRole = AccessibleRole.Graphic;
        AccessibleName = $"{design + 1:00} {SnowflakeArtwork.Names[design]}";
        AccessibleDescription = Descriptions[design];
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        float scale = DeviceDpi / 96f;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var shape = WinterPalette.Round(new RectangleF(.5f, .5f, Width - 1, Height - 1), 12 * scale);
        using var fill = new SolidBrush(WinterPalette.Card);
        using var line = new Pen(WinterPalette.Border);
        g.FillPath(fill, shape);
        g.DrawPath(line, shape);
        int imageSize = (int)(76 * scale);
        g.DrawImage(_preview, new Rectangle((Width - imageSize) / 2, (int)(12 * scale), imageSize, imageSize));
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, AccessibleName, Font,
            new Rectangle((int)(8 * scale), (int)(99 * scale), Width - (int)(16 * scale), (int)(27 * scale)),
            WinterPalette.Text, flags);
        using var small = new Font(Font.FontFamily, 8);
        TextRenderer.DrawText(g, Descriptions[_design], small,
            new Rectangle((int)(10 * scale), (int)(132 * scale), Width - (int)(20 * scale), (int)(34 * scale)),
            WinterPalette.Muted, flags);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _preview.Dispose();
        base.Dispose(disposing);
    }
}
