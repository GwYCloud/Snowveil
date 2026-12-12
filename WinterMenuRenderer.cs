using System.Drawing.Drawing2D;

namespace ZenSnow;

internal sealed class WinterMenuRenderer : ToolStripProfessionalRenderer
{
    private static readonly Color MenuTop = Color.FromArgb(19, 38, 55);
    private static readonly Color MenuBottom = Color.FromArgb(12, 26, 40);
    private static readonly Color MenuHover = Color.FromArgb(39, 69, 88);
    private static readonly Color MenuText = Color.FromArgb(229, 242, 248);
    private static readonly Color MenuMuted = Color.FromArgb(143, 174, 191);
    private static readonly Color MenuAccent = Color.FromArgb(162, 224, 232);
    private static readonly Color MenuBorder = Color.FromArgb(62, 95, 114);

    internal WinterMenuRenderer() : base(new WinterMenuColors())
    {
        RoundedEdges = true;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var fill = new LinearGradientBrush(e.AffectedBounds, MenuTop, MenuBottom, 90f);
        e.Graphics.FillRectangle(fill, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        Rectangle bounds = e.ToolStrip.ClientRectangle;
        bounds.Width = Math.Max(0, bounds.Width - 1);
        bounds.Height = Math.Max(0, bounds.Height - 1);
        using var border = new Pen(MenuBorder);
        e.Graphics.DrawRectangle(border, bounds);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        Rectangle bounds = new(Point.Empty, e.Item.Size);
        if (e.Item.Selected || e.Item.Pressed)
        {
            using var fill = new LinearGradientBrush(bounds, MenuHover,
                Color.FromArgb(31, 55, 73), LinearGradientMode.Horizontal);
            e.Graphics.FillRectangle(fill, bounds);
            using var outline = new Pen(MenuBorder);
            e.Graphics.DrawRectangle(outline, 0, 0, bounds.Width - 1, bounds.Height - 1);
            using var accent = new SolidBrush(MenuAccent);
            e.Graphics.FillRectangle(accent, 0, 3, 3, Math.Max(0, bounds.Height - 6));
        }
        else
        {
            using var fill = new SolidBrush(e.Item.Owner?.BackColor ?? MenuBottom);
            e.Graphics.FillRectangle(fill, bounds);
        }
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        using var fill = new LinearGradientBrush(e.AffectedBounds, MenuTop, MenuBottom, 90f);
        e.Graphics.FillRectangle(fill, e.AffectedBounds);
        int x = e.AffectedBounds.Right - 1;
        using var divider = new Pen(Color.FromArgb(48, MenuBorder));
        e.Graphics.DrawLine(divider, x, e.AffectedBounds.Top + 4, x, e.AffectedBounds.Bottom - 4);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.ContentRectangle.Top + e.Item.ContentRectangle.Height / 2;
        using var line = new Pen(Color.FromArgb(78, MenuBorder));
        var toolStrip = e.ToolStrip;
        if (toolStrip == null) return;
        e.Graphics.DrawLine(line, toolStrip.Padding.Left + 8, y,
            toolStrip.Width - toolStrip.Padding.Right - 8, y);
        using var glint = new Pen(Color.FromArgb(24, MenuAccent));
        e.Graphics.DrawLine(glint, toolStrip.Padding.Left + 8, y + 1,
            toolStrip.Width - toolStrip.Padding.Right - 8, y + 1);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        Rectangle box = e.ImageRectangle;
        using var fill = new SolidBrush(e.Item.Selected ? MenuHover : MenuTop);
        e.Graphics.FillRectangle(fill, box);
        using var pen = new Pen(MenuAccent, Math.Max(1.7f, box.Width / 8f))
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        e.Graphics.DrawLines(pen, new[]
        {
            new Point(box.Left + box.Width / 5, box.Top + box.Height / 2),
            new Point(box.Left + box.Width * 2 / 5, box.Top + box.Height * 4 / 5),
            new Point(box.Left + box.Width * 4 / 5, box.Top + box.Height / 5),
        });
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        Rectangle r = e.ArrowRectangle;
        Point[] points = e.Direction switch
        {
            ArrowDirection.Left => new[] { new Point(r.Right, r.Top), new Point(r.Left, r.Top + r.Height / 2), new Point(r.Right, r.Bottom) },
            ArrowDirection.Up => new[] { new Point(r.Left, r.Bottom), new Point(r.Left + r.Width / 2, r.Top), new Point(r.Right, r.Bottom) },
            ArrowDirection.Down => new[] { new Point(r.Left, r.Top), new Point(r.Left + r.Width / 2, r.Bottom), new Point(r.Right, r.Top) },
            _ => new[] { new Point(r.Left, r.Top), new Point(r.Right, r.Top + r.Height / 2), new Point(r.Left, r.Bottom) },
        };
        using var brush = new SolidBrush(e.Item?.Enabled == true ? MenuAccent : MenuMuted);
        e.Graphics.FillPolygon(brush, points);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled ? MenuMuted
            : e.Item.Selected ? Color.White
            : MenuText;
        base.OnRenderItemText(e);
    }

    private sealed class WinterMenuColors : ProfessionalColorTable
    {
        public override Color MenuBorder => WinterMenuRenderer.MenuBorder;
        public override Color MenuItemBorder => WinterMenuRenderer.MenuBorder;
        public override Color MenuItemSelected => MenuHover;
        public override Color MenuItemSelectedGradientBegin => MenuHover;
        public override Color MenuItemSelectedGradientEnd => Color.FromArgb(31, 55, 73);
        public override Color MenuItemPressedGradientBegin => Color.FromArgb(47, 80, 99);
        public override Color MenuItemPressedGradientEnd => MenuHover;
        public override Color ToolStripDropDownBackground => MenuBottom;
        public override Color ImageMarginGradientBegin => MenuTop;
        public override Color ImageMarginGradientMiddle => MenuBottom;
        public override Color ImageMarginGradientEnd => MenuBottom;
        public override Color SeparatorDark => MenuBorder;
        public override Color SeparatorLight => Color.FromArgb(24, MenuAccent);
        public override Color CheckBackground => MenuTop;
        public override Color CheckSelectedBackground => MenuHover;
    }
}
