using System.Drawing.Drawing2D;

namespace ZenSnow;

internal static class WinterPalette
{
    internal static readonly Color Background = Color.FromArgb(14, 27, 42);
    internal static readonly Color Footer = Color.FromArgb(12, 24, 37);
    internal static readonly Color Card = Color.FromArgb(24, 43, 61);
    internal static readonly Color Border = Color.FromArgb(46, 69, 88);
    internal static readonly Color Text = Color.FromArgb(234, 244, 250);
    internal static readonly Color Muted = Color.FromArgb(156, 180, 198);
    internal static readonly Color Accent = Color.FromArgb(162, 224, 232);
    internal static readonly Color Input = Color.FromArgb(17, 33, 49);

    internal static GraphicsPath Round(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class WinterCard : Panel
{
    internal Panel Content { get; }

    internal WinterCard(string title, string subtitle)
    {
        DoubleBuffered = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = WinterPalette.Background;
        Padding = new Padding(18, 14, 18, 12);
        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 3,
            BackColor = WinterPalette.Card, Margin = Padding.Empty,
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stack.Controls.Add(new Label
        {
            Text = title, AutoSize = true, ForeColor = WinterPalette.Accent,
            Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 5),
        }, 0, 0);
        stack.Controls.Add(new Label
        {
            Text = subtitle, AutoSize = true, ForeColor = WinterPalette.Muted,
            Font = new Font("Microsoft YaHei UI", 8.25f), Margin = new Padding(0, 0, 0, 10),
        }, 0, 1);
        Content = new Panel { Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
        stack.Controls.Add(Content, 0, 2);
        Controls.Add(stack);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = DeviceDpi / 96f;
        using var shape = WinterPalette.Round(new RectangleF(.5f, .5f, Width - 1, Height - 1), 14 * scale);
        using var fill = new SolidBrush(WinterPalette.Card);
        using var line = new Pen(WinterPalette.Border);
        e.Graphics.FillPath(fill, shape);
        e.Graphics.DrawPath(line, shape);
    }
}

// Static vector scenery repaints only when needed; no animation timer or media.
internal sealed class WinterHero : Control
{
    internal WinterHero()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        AccessibleName = "Snowveil · 设置";
        SetStyle(ControlStyles.Selectable, false);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        float s = DeviceDpi / 96f;
        g.ScaleTransform(s, s);
        float w = Width / s, h = Height / s;
        using var sky = new LinearGradientBrush(new RectangleF(0, 0, w, h),
            Color.FromArgb(27, 54, 74), WinterPalette.Background, 0f);
        g.FillRectangle(sky, 0, 0, w, h);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // Canvas coordinates already scale with DeviceDpi; pixel fonts avoid
        // applying the display DPI a second time through point-based text.
        using var brand = new Font("Segoe UI", 12, FontStyle.Bold, GraphicsUnit.Pixel);
        using var title = new Font("Microsoft YaHei UI", 31, FontStyle.Bold, GraphicsUnit.Pixel);
        using var subtitle = new Font("Microsoft YaHei UI", 12, FontStyle.Regular, GraphicsUnit.Pixel);
        using var text = new SolidBrush(WinterPalette.Text);
        using var muted = new SolidBrush(WinterPalette.Muted);
        using var accent = new SolidBrush(WinterPalette.Accent);
        g.DrawString("S N O W V E I L", brand, accent, 28, 18);
        g.DrawString("设置", title, text, 26, 43);
        g.DrawString("调整飘雪、风场、接雪位置与鼠标互动。", subtitle, muted, 29, 88);
        using var meta = new Font("Microsoft YaHei UI", 18, FontStyle.Bold, GraphicsUnit.Pixel);
        g.DrawString($"版本 {typeof(WinterHero).Assembly.GetName().Version?.ToString(2)}", meta, text, 29, 106);
        g.DrawString("BY 轨外有云", meta, accent, 29, 126);

        float origin = Math.Max(540, w - 306);
        var state = g.Save();
        g.TranslateTransform(origin, 0);
        using var moon = new SolidBrush(Color.FromArgb(207, 232, 240));
        g.FillEllipse(moon, 190, 25, 25, 25);
        using var stars = new SolidBrush(Color.FromArgb(157, 196, 212));
        for (int i = 0; i < 23; i++)
        {
            float x = (i * 71 + 13) % 285, y = 17 + (i * 31 % 78);
            float r = i % 3 == 0 ? 2.2f : 1.1f;
            g.FillEllipse(stars, x, y, r, r);
        }
        using var rear = new SolidBrush(Color.FromArgb(58, 92, 112));
        using var hill = new GraphicsPath();
        hill.AddBezier(-10, h, 50, 60, 180, 138, 306, 84);
        hill.AddLine(306, 84, 306, h);
        hill.CloseFigure();
        g.FillPath(rear, hill);
        DrawPine(g, 90, 107, 48, Color.FromArgb(87, 125, 143));
        DrawPine(g, 246, 105, 62, Color.FromArgb(115, 156, 170));
        DrawPine(g, 214, 116, 35, Color.FromArgb(86, 127, 145));
        using var front = new SolidBrush(Color.FromArgb(202, 226, 234));
        using var bank = new GraphicsPath();
        bank.AddBezier(-4, h - 10, 88, h - 55, 174, h + 7, 310, h - 18);
        bank.AddLine(310, h - 18, 310, h);
        bank.AddLine(310, h, -4, h);
        bank.CloseFigure();
        g.FillPath(front, bank);
        using var flake = new Pen(WinterPalette.Accent, 1.5f);
        for (int i = 0; i < 3; i++)
        {
            double angle = i * Math.PI / 3;
            float dx = (float)Math.Cos(angle) * 12, dy = (float)Math.Sin(angle) * 12;
            g.DrawLine(flake, 145 - dx, 40 - dy, 145 + dx, 40 + dy);
        }
        g.Restore(state);
    }

    private static void DrawPine(Graphics g, float x, float y, float height, Color color)
    {
        using var pine = new SolidBrush(color);
        using var snow = new Pen(Color.FromArgb(210, 233, 240), 2);
        for (int i = 0; i < 3; i++)
        {
            float top = y - height + height * i * .22f;
            float half = height * (.19f + i * .085f);
            float bottom = top + height * .49f;
            g.FillPolygon(pine, new[] { new PointF(x, top), new PointF(x - half, bottom), new PointF(x + half, bottom) });
            g.DrawLine(snow, x, top, x - half * .7f, top + height * .34f);
        }
    }
}

internal sealed class WindCompass : Control
{
    internal double Direction;
    internal double Strength;

    internal WindCompass()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        AccessibleName = "风向示意";
        SetStyle(ControlStyles.Selectable, false);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        float s = DeviceDpi / 96f;
        g.ScaleTransform(s, s);
        float w = Width / s, h = Height / s, cx = w / 2, cy = h / 2;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var ring = new Pen(WinterPalette.Border, 1);
        using var ticks = new Pen(Color.FromArgb(110, 151, 170), 1.3f);
        g.DrawEllipse(ring, cx - 30, cy - 30, 60, 60);
        for (int i = 0; i < 8; i++)
        {
            double angle = i * Math.PI / 4;
            g.DrawLine(ticks, cx + (float)Math.Cos(angle) * 27, cy + (float)Math.Sin(angle) * 27,
                cx + (float)Math.Cos(angle) * 31, cy + (float)Math.Sin(angle) * 31);
        }
        using var font = new Font("Microsoft YaHei UI", 10, FontStyle.Regular, GraphicsUnit.Pixel);
        using var ink = new SolidBrush(WinterPalette.Muted);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("上", font, ink, new PointF(cx, cy - 43), format);
        g.DrawString("下", font, ink, new PointF(cx, cy + 43), format);
        g.DrawString("左", font, ink, new PointF(cx - 43, cy), format);
        g.DrawString("右", font, ink, new PointF(cx + 43, cy), format);
        if (Strength > 0)
        {
            double angle = Direction * Math.PI / 180;
            float dx = (float)Math.Cos(angle), dy = (float)Math.Sin(angle);
            using var arrow = new Pen(WinterPalette.Accent, 2.6f) { EndCap = LineCap.ArrowAnchor };
            g.DrawLine(arrow, cx - dx * 18, cy - dy * 18, cx + dx * 23, cy + dy * 23);
        }
        else
        {
            using var center = new SolidBrush(WinterPalette.Muted);
            g.FillEllipse(center, cx - 3, cy - 3, 6, 6);
        }
    }
}
