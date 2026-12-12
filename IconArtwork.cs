using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ZenSnow;

internal static class IconArtwork
{
    private static readonly Dictionary<string, string> Palette = new()
    {
        ["ground"] = "#153342", ["ice"] = "#7FE4DE", ["snow"] = "#F5FCFF",
    };
    private static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

    internal static Icon Load(bool tray = false, int size = 32)
    {
        string resource = tray ? "ZenSnow.Assets.ZenSnow-tray.ico" : "ZenSnow.Assets.ZenSnow.ico";
        using var stream = typeof(IconArtwork).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing bundled icon: " + resource);
        // Select PNG frames explicitly: the framework ICO selector can prefer
        // 128px to the directory's zero-encoded 256px frame.
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt16() != 0 || reader.ReadUInt16() != 1)
            throw new InvalidDataException("Invalid bundled icon header.");
        int count = reader.ReadUInt16(), best = int.MaxValue, offset = 0, length = 0;
        for (int i = 0; i < count; i++)
        {
            int width = reader.ReadByte(); if (width == 0) width = 256;
            reader.ReadByte(); reader.ReadByte(); reader.ReadByte();
            reader.ReadUInt16(); reader.ReadUInt16();
            int bytes = reader.ReadInt32(), start = reader.ReadInt32();
            int score = Math.Abs(width - size) * 2 + (width < size ? 1 : 0);
            if (score >= best) continue;
            best = score; offset = start; length = bytes;
        }
        if (length <= 0 || offset < 6 + count * 16 || offset + length > stream.Length)
            throw new InvalidDataException("Invalid bundled icon frame.");
        stream.Position = offset;
        using var png = new MemoryStream(reader.ReadBytes(length));
        using var bitmap = new Bitmap(png);
        IntPtr handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally { Native.DestroyIcon(handle); }
    }

    internal static void Export(string sourceRoot)
    {
        string assets = Path.Combine(Path.GetFullPath(sourceRoot), "Assets");
        var main = XDocument.Load(Path.Combine(assets, "icon-master.svg"));
        var small = XDocument.Load(Path.Combine(assets, "icon-small-master.svg"));
        ResolvePalette(main); ResolvePalette(small);
        main.Save(Path.Combine(assets, "ZenSnow.svg"));
        small.Save(Path.Combine(assets, "ZenSnow-small.svg"));
        WriteIco(Path.Combine(assets, "ZenSnow.ico"), size => Render(size <= 32 ? small : main, size));
        WriteIco(Path.Combine(assets, "ZenSnow-tray.ico"), size => Render(small, size));
        using (var preview = Render(main, 256)) preview.Save(Path.Combine(assets, "ZenSnow.png"));
        using var board = new Bitmap(660, 290, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(board))
        using (var label = new Font("Segoe UI", 9))
        {
            g.Clear(Color.FromArgb(242, 247, 249));
            using var dark = new SolidBrush(Color.FromArgb(19, 28, 37));
            g.FillRectangle(dark, 0, 145, board.Width, 145);
            int[] shown = { 16, 24, 32, 48, 64, 100 };
            for (int row = 0; row < 2; row++)
            for (int i = 0; i < shown.Length; i++)
            {
                int size = shown[i], x = 14 + i * 108;
                using var icon = Render(size <= 32 ? small : main, size);
                g.DrawImageUnscaled(icon, x + (100 - size) / 2, 10 + row * 145);
                g.DrawString($"{size}px", label, row == 0 ? Brushes.Black : Brushes.White, x + 24, 116 + row * 145);
            }
        }
        board.Save(Path.Combine(assets, "icon-review.png"));
        var audit = new
        {
            name = "落雪成丘", sizes = Sizes, svg = true, embeddedFonts = false,
            snowOnGround = Contrast(Palette["snow"], Palette["ground"]),
            iceOnGround = Contrast(Palette["ice"], Palette["ground"]),
            smallMark = "Simplified crystal and thicker snow base at 16–32px; no window frame",
        };
        File.WriteAllText(Path.Combine(assets, "icon-audit.json"), JsonSerializer.Serialize(audit,
            new JsonSerializerOptions { WriteIndented = true }));
        Log.Info($"ICON EXPORT PASS: {assets}; app/tray ICO {string.Join(",", Sizes)}px");
    }

    private static void ResolvePalette(XDocument document)
    {
        foreach (var element in document.Root!.Elements())
            element.SetAttributeValue("fill", Palette[(string)element.Attribute("data-color")!]);
    }

    private static float Number(XElement e, string name) =>
        float.Parse((string?)e.Attribute(name) ?? "0", CultureInfo.InvariantCulture);

    private static Bitmap Render(XDocument document, int size)
    {
        int scale = 4;
        using var large = new Bitmap(size * scale, size * scale, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(large))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(size * scale / 100f, size * scale / 100f);
            foreach (var e in document.Root!.Elements())
            {
                var saved = g.Save();
                if ((string?)e.Attribute("transform") is { } transform)
                {
                    var numbers = Regex.Matches(transform, @"-?\d+(?:\.\d+)?").Select(m =>
                        float.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
                    g.TranslateTransform(numbers[1], numbers[2]);
                    g.RotateTransform(numbers[0]);
                    g.TranslateTransform(-numbers[1], -numbers[2]);
                }
                using var brush = new SolidBrush(ColorTranslator.FromHtml((string)e.Attribute("fill")!));
                if (e.Name.LocalName == "circle")
                    g.FillEllipse(brush, Number(e, "cx") - Number(e, "r"), Number(e, "cy") - Number(e, "r"),
                        Number(e, "r") * 2, Number(e, "r") * 2);
                else if (e.Name.LocalName == "rect")
                {
                    float x = Number(e, "x"), y = Number(e, "y"), w = Number(e, "width"), h = Number(e, "height");
                    float d = Math.Min(Number(e, "rx") * 2, Math.Min(w, h));
                    using var path = new GraphicsPath();
                    if (d <= 0) path.AddRectangle(new RectangleF(x, y, w, h));
                    else
                    {
                        path.AddArc(x, y, d, d, 180, 90); path.AddArc(x + w - d, y, d, d, 270, 90);
                        path.AddArc(x + w - d, y + h - d, d, d, 0, 90); path.AddArc(x, y + h - d, d, d, 90, 90);
                        path.CloseFigure();
                    }
                    g.FillPath(brush, path);
                }
                else if (e.Name.LocalName == "path")
                {
                    var geometry = System.Windows.Media.Geometry.Parse((string)e.Attribute("d")!)
                        .GetFlattenedPathGeometry(0.03, System.Windows.Media.ToleranceType.Absolute);
                    using var path = new GraphicsPath(FillMode.Alternate);
                    foreach (var figure in geometry.Figures)
                    {
                        var points = new List<PointF> { new((float)figure.StartPoint.X, (float)figure.StartPoint.Y) };
                        foreach (var segment in figure.Segments.OfType<System.Windows.Media.PolyLineSegment>())
                            points.AddRange(segment.Points.Select(p => new PointF((float)p.X, (float)p.Y)));
                        if (points.Count < 2) continue;
                        path.StartFigure(); path.AddLines(points.ToArray());
                        if (figure.IsClosed) path.CloseFigure();
                    }
                    g.FillPath(brush, path);
                }
                g.Restore(saved);
            }
        }
        var result = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(result))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(large, new Rectangle(0, 0, size, size));
        }
        return result;
    }

    private static void WriteIco(string path, Func<int, Bitmap> render)
    {
        var frames = Sizes.Select(size =>
        {
            using var bmp = render(size);
            using var png = new MemoryStream();
            bmp.Save(png, ImageFormat.Png);
            return (Size: size, Bytes: png.ToArray());
        }).ToArray();
        using var output = new BinaryWriter(File.Create(path));
        output.Write((ushort)0); output.Write((ushort)1); output.Write((ushort)frames.Length);
        int offset = 6 + frames.Length * 16;
        foreach (var frame in frames)
        {
            output.Write((byte)(frame.Size == 256 ? 0 : frame.Size));
            output.Write((byte)(frame.Size == 256 ? 0 : frame.Size));
            output.Write((byte)0); output.Write((byte)0);
            output.Write((ushort)1); output.Write((ushort)32);
            output.Write(frame.Bytes.Length); output.Write(offset);
            offset += frame.Bytes.Length;
        }
        foreach (var frame in frames) output.Write(frame.Bytes);
    }

    private static double Contrast(string first, string second)
    {
        static double Light(string hex)
        {
            var c = ColorTranslator.FromHtml(hex);
            static double Channel(byte value) { double v = value / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        }
        double a = Light(first), b = Light(second);
        return Math.Round((Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05), 2);
    }

    internal static void RunChecks(Action<bool, string> check)
    {
        foreach (bool tray in new[] { false, true })
        {
            bool valid = true;
            foreach (int size in Sizes)
            {
                using var icon = Load(tray, size);
                using var bitmap = icon.ToBitmap();
                Log.Info($"ICON FRAME: tray={tray} requested={size} selected={icon.Width}x{icon.Height}"
                    + $" bitmap={bitmap.Width}x{bitmap.Height} alpha={bitmap.GetPixel(bitmap.Width / 2, bitmap.Height * 75 / 100).A}");
                valid &= icon.Width == size && bitmap.Width == size && bitmap.GetPixel(size / 2, size * 75 / 100).A > 100;
            }
            check(valid, $"{(tray ? "tray" : "application")} icon decodes at all nine native sizes from 16 to 256px");
        }
        check(Contrast(Palette["snow"], Palette["ground"]) >= 3
            && Contrast(Palette["ice"], Palette["ground"]) >= 3,
            "both snow and the icy drift base exceed 3:1 measured contrast against their icon tile");
    }
}
