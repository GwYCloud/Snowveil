using System.Drawing.Drawing2D;

namespace ZenSnow;

// A clipped content viewport and a painted scrollbar. No native light-colored
// scroll track, global theme changes, hooks or extra rendering timers.
internal sealed class WinterScrollPanel : Panel
{
    private readonly Panel _viewport = new() { Dock = DockStyle.Fill };
    private readonly WinterScrollBar _bar = new() { Dock = DockStyle.Right, Width = 18 };
    private Control? _content;
    private int _offset;
    private bool _arranging;

    internal WinterScrollPanel()
    {
        DoubleBuffered = true;
        BackColor = WinterPalette.Background;
        Controls.Add(_viewport);
        Controls.Add(_bar);
        _bar.ScrollTo += SetOffset;
        _viewport.SizeChanged += (_, _) => ArrangeContent();
    }

    internal void SetContent(Control content)
    {
        _content = content;
        content.Dock = DockStyle.None;
        content.AutoSize = false;
        _viewport.Controls.Add(content);
        content.Layout += (_, _) => { if (!_arranging) ArrangeContent(); };
        ObserveFocus(content);
        ArrangeContent();
    }

    private void ObserveFocus(Control parent)
    {
        parent.Enter += (_, _) =>
        {
            if (_content == null || ReferenceEquals(parent, _content)) return;
            var bounds = _viewport.RectangleToClient(parent.RectangleToScreen(parent.ClientRectangle));
            if (bounds.Top < 0) SetOffset(_offset + bounds.Top - 8);
            else if (bounds.Bottom > _viewport.Height) SetOffset(_offset + bounds.Bottom - _viewport.Height + 8);
        };
        foreach (Control child in parent.Controls) ObserveFocus(child);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        ArrangeContent();
    }

    private void ArrangeContent()
    {
        if (_arranging || _content == null || _viewport.Width <= 0) return;
        _arranging = true;
        try
        {
            // First reserve the rail, then hide it when the full content fits.
            _bar.Visible = true;
            base.OnLayout(new LayoutEventArgs(this, null));
            int width = _viewport.Width;
            int height = _content.GetPreferredSize(new Size(width, 0)).Height;
            if (height <= _viewport.Height)
            {
                _bar.Visible = false;
                base.OnLayout(new LayoutEventArgs(this, null));
                width = _viewport.Width;
                height = _content.GetPreferredSize(new Size(width, 0)).Height;
            }
            _content.SetBounds(0, -_offset, width, height);
            _bar.SetRange(height, _viewport.Height, _offset);
            SetOffset(_offset);
        }
        finally { _arranging = false; }
    }

    private void SetOffset(int value)
    {
        if (_content == null) return;
        _offset = Math.Clamp(value, 0, Math.Max(0, _content.Height - _viewport.Height));
        _content.Top = -_offset;
        _bar.SetRange(_content.Height, _viewport.Height, _offset);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        int lines = SystemInformation.MouseWheelScrollLines;
        int step = lines < 0 ? _viewport.Height : Math.Max(1, lines) * (int)(18 * DeviceDpi / 96f);
        SetOffset(_offset - e.Delta * step / 120);
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        base.OnMouseWheel(e);
    }

    internal static void RunChecks(SettingsWindow window, Action<bool, string> check)
    {
        static IEnumerable<Control> All(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (var nested in All(child)) yield return nested;
            }
        }
        var panel = All(window).OfType<WinterScrollPanel>().Single(p => p.AccessibleName == "效果设置页面");
        var size = window.ClientSize;
        window.ClientSize = new Size(850, 740);
        window.PerformLayout();
        panel.ArrangeContent();
        var content = panel._content!;
        var style = All(content).OfType<ComboBox>().Single(c => c.AccessibleName == "落雪形态");
        bool styleFits = true;
        for (Control? child = style; child?.Parent != null && child != content; child = child.Parent)
            styleFits &= child.Left >= 0 && child.Right <= child.Parent.ClientSize.Width;
        check(styleFits, "the snowflake selector and its arrow fit inside the card when the settings window is narrow");
        bool windFits = true;
        foreach (var input in All(content).OfType<NumericUpDown>()
            .Where(c => c.AccessibleName?.StartsWith("风") == true
                || c.AccessibleName?.StartsWith("鼠标风") == true))
        {
            windFits &= input.Width >= 90;
            for (Control? child = input; child?.Parent != null && child != content; child = child.Parent)
                windFits &= child.Left >= 0 && child.Right <= child.Parent.ClientSize.Width;
        }
        check(windFits, "natural and mouse wind inputs retain their full width within every ancestor at minimum window size");
        int height = content.Height;
        panel.OnMouseWheel(new HandledMouseEventArgs(MouseButtons.None, 0, 0, 0, -120));
        check(panel._offset > 0 && content.Top == -panel._offset && content.Height == height,
            "winter scrollbar wheel moves the real settings content without changing its layout or height");
        panel.OnMouseWheel(new HandledMouseEventArgs(MouseButtons.None, 0, 0, 0, -12000));
        var bottomCheck = All(content).OfType<CheckBox>()
            .Single(c => c.AccessibleName == "应用的标准状态栏接雪");
        var bounds = panel._viewport.RectangleToClient(bottomCheck.RectangleToScreen(bottomCheck.ClientRectangle));
        check(panel._offset == Math.Max(0, content.Height - panel._viewport.Height)
            && bounds.Top >= 0 && bounds.Bottom <= panel._viewport.Height,
            "winter scrollbar reaches the last checkbox and clamps at the content bottom");
        panel.OnMouseWheel(new HandledMouseEventArgs(MouseButtons.None, 0, 0, 0, 12000));
        check(panel._offset == 0 && content.Top == 0,
            "winter scrollbar clamps at the top after reverse wheel scrolling");
        panel.SetOffset(int.MaxValue);
        window.ClientSize = new Size(1100, 4000);
        window.PerformLayout();
        panel.ArrangeContent();
        check(panel._offset == 0 && content.Top == 0 && !panel._bar.Visible,
            "enlarging the settings window restores the content origin and hides an unnecessary scrollbar");
        window.ClientSize = size;
    }

    internal static void RunGuideChecks(SettingsWindow window, Action<bool, string> check)
    {
        static IEnumerable<Control> All(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (var nested in All(child)) yield return nested;
            }
        }
        var panel = All(window).OfType<WinterScrollPanel>().Single(p => p.AccessibleName == "介绍与用法页面");
        var savedSize = window.ClientSize;
        window.ClientSize = new Size(850, 740);
        window.PerformLayout();
        panel.ArrangeContent();
        var content = panel._content!;
        check(All(content).OfType<Label>().All(label => label.Height >= TextRenderer.MeasureText(
            label.Text, label.Font, new Size(label.Width, 0),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height),
            "guide paragraphs wrap within their allocated height at a narrow window size");
        var last = All(content).OfType<IceFormTile>().Last();
        panel.OnMouseWheel(new HandledMouseEventArgs(MouseButtons.None, 0, 0, 0, -120000));
        // The form is intentionally unshown in regression checks. Use managed
        // layout bounds: HWND screen mapping omits uncreated ancestor windows.
        var bounds = last.Bounds;
        bounds.Offset(content.Location);
        check(last.Parent == content && bounds.Top >= 0 && bounds.Bottom <= panel._viewport.Height
            && panel._offset == Math.Max(0, content.Height - panel._viewport.Height),
            "the introduction scrolls to the final illustrated ice form without clipping");
        panel.OnMouseWheel(new HandledMouseEventArgs(MouseButtons.None, 0, 0, 0, 120000));
        check(panel._offset == 0 && content.Top == 0, "the introduction has an independent scroll position and returns to its top");
        window.ClientSize = savedSize;
    }
}

internal sealed class WinterScrollBar : Control
{
    internal event Action<int>? ScrollTo;
    private int _contentHeight, _viewportHeight, _offset, _dragStart, _dragOffset;
    private bool _hover, _dragging;

    internal WinterScrollBar()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = WinterPalette.Background;
        AccessibleName = "设置内容滚动条";
        AccessibleRole = AccessibleRole.ScrollBar;
        TabStop = true;
        Cursor = Cursors.Hand;
    }

    internal void SetRange(int contentHeight, int viewportHeight, int offset)
    {
        if ((_contentHeight, _viewportHeight, _offset) == (contentHeight, viewportHeight, offset)) return;
        _contentHeight = contentHeight;
        _viewportHeight = viewportHeight;
        _offset = offset;
        Invalidate();
    }

    private RectangleF Thumb()
    {
        float margin = 8 * DeviceDpi / 96f;
        float travel = Math.Max(1, Height - margin * 2);
        float height = Math.Min(travel, Math.Max(36 * DeviceDpi / 96f,
            travel * _viewportHeight / Math.Max(1, _contentHeight)));
        float y = margin + (travel - height) * _offset / Math.Max(1, _contentHeight - _viewportHeight);
        float width = Math.Max(5, Width * .36f);
        return new RectangleF((Width - width) / 2, y, width, height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float margin = 8 * DeviceDpi / 96f;
        var track = new RectangleF(Width * .32f, margin, Width * .36f, Math.Max(1, Height - margin * 2));
        using var trackShape = WinterPalette.Round(track, track.Width / 2);
        using var trackInk = new SolidBrush(Color.FromArgb(29, 49, 66));
        e.Graphics.FillPath(trackInk, trackShape);
        var thumb = Thumb();
        using var shape = WinterPalette.Round(thumb, thumb.Width / 2);
        using var fill = new SolidBrush(_dragging ? Color.FromArgb(201, 242, 247)
            : _hover || Focused ? WinterPalette.Accent : Color.FromArgb(103, 164, 184));
        e.Graphics.FillPath(fill, shape);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down or Keys.PageUp
        or Keys.PageDown or Keys.Home or Keys.End || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int line = (int)(36 * DeviceDpi / 96f);
        int? next = e.KeyCode switch
        {
            Keys.Up => _offset - line, Keys.Down => _offset + line,
            Keys.PageUp => _offset - _viewportHeight, Keys.PageDown => _offset + _viewportHeight,
            Keys.Home => 0, Keys.End => _contentHeight, _ => null,
        };
        if (next.HasValue) { ScrollTo?.Invoke(next.Value); e.Handled = true; e.SuppressKeyPress = true; }
        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        var thumb = Thumb();
        if (thumb.Contains(e.Location))
        {
            _dragging = Capture = true;
            _dragStart = e.Y; _dragOffset = _offset;
            Invalidate();
        }
        else ScrollTo?.Invoke(_offset + (e.Y < thumb.Top ? -1 : 1) * _viewportHeight * 9 / 10);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;
        float travel = Height - 16 * DeviceDpi / 96f - Thumb().Height;
        if (travel <= 0) return;
        ScrollTo?.Invoke(_dragOffset + (int)((e.Y - _dragStart)
            * (long)Math.Max(0, _contentHeight - _viewportHeight) / travel));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) { _dragging = Capture = false; Invalidate(); }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture) { _dragging = false; Invalidate(); }
        base.OnMouseCaptureChanged(e);
    }
}
