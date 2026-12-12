namespace ZenSnow;

/// <summary>Physical pixels relative to the virtual desktop origin.</summary>
internal sealed class DesktopLayout
{
    public Rectangle[] Displays { get; }

    public DesktopLayout(Rectangle virtualBounds, IEnumerable<Rectangle> displays)
    {
        Displays = displays.Select(r => Rectangle.Intersect(r, virtualBounds))
            .Where(r => r.Width > 0 && r.Height > 0)
            .Select(r => new Rectangle(r.X - virtualBounds.X, r.Y - virtualBounds.Y, r.Width, r.Height))
            .ToArray();
        if (Displays.Length == 0)
            Displays = new[] { new Rectangle(0, 0, Math.Max(1, virtualBounds.Width), Math.Max(1, virtualBounds.Height)) };
    }

    public Rectangle SpawnDisplay(double sample)
    {
        double slot = Math.Clamp(sample, 0, 0.999999999) * Displays.Sum(r => (double)r.Width);
        foreach (var display in Displays)
        {
            slot -= display.Width;
            if (slot < 0) return display;
        }
        return Displays[^1];
    }

    public bool Contains(double x, double y) =>
        Displays.Any(r => x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom);

    public static bool CoversDisplay(Rectangle window, Rectangle display) =>
        window.Left <= display.Left + 1 && window.Top <= display.Top + 1
        && window.Right >= display.Right - 1 && window.Bottom >= display.Bottom - 1;
}
