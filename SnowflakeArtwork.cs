using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;

namespace ZenSnow;

// Individually drawn snowflakes and ice forms. The same paths produce the SVG
// originals, transparent PNGs and the tiny alpha masks used by the renderer.
internal static class SnowflakeArtwork
{
    internal const int Count = 16;
    internal const int FirstFamily = 3;
    internal const int FamilyCount = FirstFamily + Count;
    internal static readonly string[] Names =
        { "枝晶", "羽枝", "霜叶", "冰针", "六角环", "星冠", "双轮晶", "蕨枝", "花瓣晶", "冰簇",
          "冰柳叶", "霜银杏", "冰枫叶", "冰羽", "薄冰片", "冰芽枝" };

    internal static Color Tint(int design) => design switch
    {
        10 => Color.FromArgb(181, 233, 255),
        11 => Color.FromArgb(204, 229, 255),
        12 => Color.FromArgb(190, 243, 246),
        13 => Color.FromArgb(206, 239, 255),
        14 => Color.FromArgb(173, 222, 255),
        15 => Color.FromArgb(198, 239, 248),
        _ => Color.White,
    };

    private sealed class Ink : IDisposable
    {
        internal readonly List<(GraphicsPath Path, float Width, bool Fill)> Paths = new();
        internal readonly StringBuilder Svg = new();
        private static string N(float value) => value.ToString("0.####", CultureInfo.InvariantCulture);
        internal void Line(float width, params PointF[] points)
        {
            var path = new GraphicsPath();
            path.AddLines(points);
            Paths.Add((path, width, false));
            Svg.Append("<polyline fill=\"none\" stroke=\"white\" stroke-width=\"").Append(N(width))
                .Append("\" points=\"");
            foreach (var point in points) Svg.Append(N(point.X)).Append(',').Append(N(point.Y)).Append(' ');
            Svg.Append("\"/>\n");
        }
        internal void Polygon(params PointF[] points)
        {
            var path = new GraphicsPath();
            path.AddPolygon(points);
            Paths.Add((path, 0, true));
            Svg.Append("<polygon fill=\"white\" points=\"");
            foreach (var point in points) Svg.Append(N(point.X)).Append(',').Append(N(point.Y)).Append(' ');
            Svg.Append("\"/>\n");
        }
        internal void Petal(PointF a, PointF b, PointF c, PointF d, PointF e, PointF f)
        {
            var path = new GraphicsPath();
            path.AddBezier(a, b, c, d);
            path.AddBezier(d, e, f, a);
            path.CloseFigure();
            Paths.Add((path, 0, true));
            Svg.Append("<path fill=\"white\" d=\"M").Append(N(a.X)).Append(' ').Append(N(a.Y))
                .Append(" C").Append(N(b.X)).Append(' ').Append(N(b.Y)).Append(' ')
                .Append(N(c.X)).Append(' ').Append(N(c.Y)).Append(' ').Append(N(d.X)).Append(' ').Append(N(d.Y))
                .Append(" C").Append(N(e.X)).Append(' ').Append(N(e.Y)).Append(' ')
                .Append(N(f.X)).Append(' ').Append(N(f.Y)).Append(' ').Append(N(a.X)).Append(' ').Append(N(a.Y))
                .Append("Z\"/>\n");
        }
        public void Dispose() { foreach (var item in Paths) item.Path.Dispose(); }
    }

    private static PointF Rotate(float x, float y, double angle) =>
        new((float)(x * Math.Cos(angle) - y * Math.Sin(angle)),
            (float)(x * Math.Sin(angle) + y * Math.Cos(angle)));

    private static Ink Draw(int design)
    {
        var ink = new Ink();
        if (design >= 10)
        {
            DrawIceForm(ink, design);
            return ink;
        }
        void Ring(float radius, float width, float turn = 0)
        {
            var points = Enumerable.Range(0, 7).Select(i =>
                Rotate(0, -radius, i * Math.PI / 3 + turn)).ToArray();
            ink.Line(width, points);
        }
        for (int arm = 0; arm < 6; arm++)
        {
            double angle = arm * Math.PI / 3;
            PointF P(float x, float y) => Rotate(x, y, angle);
            void Stem(float end = 1, float width = .09f) => ink.Line(width, P(0, 0), P(0, -end));
            void Twig(float at, float spread, float rise, float width = .075f)
            {
                ink.Line(width, P(-spread, -at - rise), P(0, -at), P(spread, -at - rise));
            }
            void Leaf(float at, float length, float width)
            {
                ink.Polygon(P(0, -at), P(-width, -at - length * .45f),
                    P(0, -at - length), P(width, -at - length * .45f));
            }
            switch (design)
            {
                case 0: // Open dendrite: two broad pairs of branches.
                    Stem();
                    Twig(.40f, .24f, .22f);
                    Twig(.70f, .15f, .15f);
                    break;
                case 1: // Feather: a tapering comb of fine needles.
                    Stem(1, .075f);
                    Twig(.24f, .25f, .20f, .065f);
                    Twig(.43f, .22f, .20f, .065f);
                    Twig(.62f, .16f, .18f, .065f);
                    Twig(.80f, .10f, .13f, .06f);
                    break;
                case 2: // Broad ice leaves with a narrow stem.
                    Stem(.98f, .075f);
                    Leaf(.34f, .62f, .17f);
                    ink.Polygon(P(0, -.35f), P(-.30f, -.53f), P(-.29f, -.73f), P(-.08f, -.60f));
                    ink.Polygon(P(0, -.35f), P(.30f, -.53f), P(.29f, -.73f), P(.08f, -.60f));
                    break;
                case 3: // Needle: long clear tips and a single short fork.
                    Stem(1, .085f);
                    Twig(.73f, .13f, .17f, .065f);
                    Leaf(.12f, .30f, .075f);
                    break;
                case 4: // Open hexagonal plate and short forked spokes.
                    if (arm == 0) Ring(.62f, .10f);
                    ink.Line(.085f, P(0, -.58f), P(0, -1));
                    Twig(.80f, .105f, .11f, .065f);
                    ink.Line(.065f, P(0, 0), P(0, -.27f));
                    break;
                case 5: // Faceted star crown: broad six points.
                    ink.Polygon(P(0, -.15f), P(-.18f, -.48f), P(0, -1),
                        P(.18f, -.48f));
                    Twig(.67f, .18f, .10f, .07f);
                    if (arm == 0) Ring(.36f, .065f, (float)Math.PI / 6);
                    break;
                case 6: // Two concentric open rings with capped arms.
                    Stem(.98f, .075f);
                    if (arm == 0) { Ring(.36f, .075f); Ring(.69f, .075f); }
                    Twig(.84f, .12f, .09f, .075f);
                    break;
                case 7: // Fern: offset side branchlets with secondary veins.
                    Stem(1, .08f);
                    Twig(.30f, .25f, .23f, .07f);
                    Twig(.53f, .21f, .21f, .07f);
                    Twig(.76f, .12f, .13f, .065f);
                    foreach (float side in new[] { -1f, 1f })
                    {
                        ink.Line(.055f, P(side * .14f, -.43f), P(side * .26f, -.43f));
                        ink.Line(.055f, P(side * .14f, -.43f), P(side * .14f, -.59f));
                        ink.Line(.055f, P(side * .12f, -.65f), P(side * .24f, -.65f));
                    }
                    break;
                case 8: // Rounded ice petals joined at a small center.
                    Stem(.97f, .06f);
                    ink.Petal(P(0, -.18f), P(-.23f, -.42f), P(-.19f, -.79f),
                        P(0, -.97f), P(.19f, -.79f), P(.23f, -.42f));
                    break;
                case 9: // Alternating large and small diamond clusters.
                    Stem(1, .065f);
                    Leaf(.48f, arm % 2 == 0 ? .52f : .38f, arm % 2 == 0 ? .16f : .12f);
                    Twig(.32f, .17f, .13f, .085f);
                    Leaf(.10f, .25f, .075f);
                    break;
            }
        }
        // All forms retain a white center, even at the smallest display size.
        ink.Polygon(Enumerable.Range(0, 6).Select(i => Rotate(0, -.16f, i * Math.PI / 3)).ToArray());
        return ink;
    }

    private static void DrawIceForm(Ink ink, int design)
    {
        PointF P(float x, float y) => new(x, y);
        switch (design)
        {
            case 10: // A single slender willow leaf with a curved outline.
                ink.Petal(P(-.16f, .76f), P(-.59f, .12f), P(-.30f, -.63f),
                    P(.28f, -.98f), P(.48f, -.26f), P(.28f, .43f));
                ink.Line(.065f, P(-.22f, .96f), P(-.16f, .76f), P(.28f, -.98f));
                break;
            case 11: // Ginkgo fan: scalloped edge, open center and radiating veins.
                ink.Polygon(P(-.04f, .40f), P(-.79f, -.12f), P(-.88f, -.40f),
                    P(-.70f, -.65f), P(-.43f, -.77f), P(-.14f, -.72f),
                    P(0, -.48f), P(.14f, -.72f), P(.43f, -.77f),
                    P(.70f, -.65f), P(.88f, -.40f), P(.79f, -.12f), P(.04f, .40f),
                    P(.30f, -.38f), P(0, -.23f), P(-.30f, -.38f));
                ink.Line(.085f, P(0, .91f), P(0, .25f));
                foreach (float side in new[] { -1f, 1f })
                {
                    ink.Line(.06f, P(0, .34f), P(side * .42f, -.57f));
                    ink.Line(.055f, P(0, .30f), P(side * .72f, -.36f));
                }
                break;
            case 12: // Five-lobed maple silhouette, including its long stem.
                ink.Polygon(P(0, -.96f), P(.20f, -.47f), P(.34f, -.62f),
                    P(.38f, -.19f), P(.82f, -.36f), P(.66f, -.03f),
                    P(.90f, .10f), P(.43f, .34f), P(.48f, .52f),
                    P(.07f, .42f), P(0, .51f), P(-.07f, .42f),
                    P(-.48f, .52f), P(-.43f, .34f), P(-.90f, .10f),
                    P(-.66f, -.03f), P(-.82f, -.36f), P(-.38f, -.19f),
                    P(-.34f, -.62f), P(-.20f, -.47f));
                ink.Line(.075f, P(0, .94f), P(0, .16f));
                break;
            case 13: // An asymmetric feather, with separated barbs.
                ink.Line(.08f, P(-.25f, .96f), P(-.02f, -.17f), P(.25f, -.96f));
                for (int i = 0; i < 6; i++)
                {
                    float y = .58f - i * .23f, x = -.16f + i * .055f;
                    float width = i == 0 ? .20f : i == 5 ? .16f : .37f;
                    ink.Line(.075f, P(x - width, y - .27f), P(x, y), P(x + width * .78f, y - .38f));
                }
                break;
            case 14: // An open faceted shard, with a luminous diagonal spine.
                ink.Line(.09f, P(-.56f, .62f), P(-.31f, -.59f), P(.31f, -.96f),
                    P(.57f, .22f), P(-.07f, .87f), P(-.56f, .62f));
                ink.Polygon(P(-.56f, .62f), P(-.05f, -.20f), P(.31f, -.96f),
                    P(.12f, .21f), P(-.07f, .87f));
                ink.Line(.06f, P(-.31f, -.59f), P(-.05f, -.20f), P(.57f, .22f));
                break;
            case 15: // A sprig carrying three pairs of frozen buds.
                ink.Line(.08f, P(-.12f, .97f), P(.02f, -.38f), P(.10f, -.96f));
                for (int i = 0; i < 3; i++)
                {
                    float y = .55f - i * .47f, x = -.08f + i * .045f;
                    foreach (float side in new[] { -1f, 1f })
                    {
                        float spread = i == 2 ? .25f : .42f;
                        ink.Petal(P(x, y), P(x + side * .08f, y - .29f),
                            P(x + side * spread, y - .40f), P(x + side * spread, y - .37f),
                            P(x + side * (spread + .01f), y - .05f), P(x + side * .17f, y + .02f));
                    }
                }
                break;
        }
    }

    internal static unsafe byte[] MakeMask(int size, int design)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        ArgumentOutOfRangeException.ThrowIfNegative(design);
        if (design >= Count) throw new ArgumentOutOfRangeException(nameof(design));
        const int samples = 4;
        using var bitmap = new Bitmap(size * samples, size * samples, PixelFormat.Format32bppArgb);
        using var ink = Draw(design);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(size * samples * .5f, size * samples * .5f);
            float radius = size * samples * .43f;
            g.ScaleTransform(radius, radius);
            using var white = new SolidBrush(Color.White);
            float smallSizeInk = Math.Max(1, 12f / size);
            foreach (var item in ink.Paths)
            {
                if (item.Fill) g.FillPath(white, item.Path);
                else
                {
                    using var pen = new Pen(Color.White, item.Width * smallSizeInk)
                    { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                    g.DrawPath(pen, item.Path);
                }
            }
        }
        var alpha = new byte[size * size];
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int sum = 0;
                for (int sy = 0; sy < samples; sy++)
                for (int sx = 0; sx < samples; sx++)
                    sum += ((byte*)data.Scan0)[(y * samples + sy) * data.Stride + (x * samples + sx) * 4 + 3];
                alpha[y * size + x] = (byte)((sum + samples * samples / 2) / (samples * samples));
            }
        }
        finally { bitmap.UnlockBits(data); }
        return alpha;
    }

    private static Bitmap ToBitmap(byte[] mask, int size, Color tint)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++) bitmap.SetPixel(x, y, Color.FromArgb(mask[y * size + x], tint));
        return bitmap;
    }

    internal static Bitmap CreatePreview(int size, int design) => ToBitmap(MakeMask(size, design), size, Tint(design));

    internal static void RunChecks(Action<bool, string> check)
    {
        foreach (int size in new[] { 8, 10, 14, 28, 64 })
        {
            var masks = Enumerable.Range(0, Count).Select(i => MakeMask(size, i)).ToArray();
            check(masks.All(mask => mask.Length == size * size
                && mask.Any(a => a > 128) && mask.Any(a => a is > 0 and < 255)),
                $"all {Count} drawn ice forms remain visible and antialiased at {size}px");
            check(masks.Select(Convert.ToBase64String).Distinct().Count() == Count,
                $"all {Count} drawn silhouettes remain distinct at {size}px");
            check(masks.All(mask => mask[0] == 0 && mask[size - 1] == 0
                && mask[(size - 1) * size] == 0 && mask[^1] == 0
                && Enumerable.Range(0, size).All(i =>
                    mask[i] < 192 && mask[(size - 1) * size + i] < 192
                    && mask[i * size] < 192 && mask[i * size + size - 1] < 192)),
                $"drawn snowflakes have clear corners and no opaque clipped tips at {size}px");
            check(Enumerable.Range(0, Count).All(i => masks[i].SequenceEqual(MakeMask(size, i))),
                $"snowflake drawing is deterministic at {size}px");
        }
        var distribution = Enumerable.Range(0, 16000).Select(i =>
            OverlayWindow.SpriteFamily(SnowStyle.HandDrawn, (i + .5) / 16000 * Math.PI * 2))
            .GroupBy(i => i).ToDictionary(group => group.Key, group => group.Count());
        check(distribution.Count == Count + 1 && distribution[0] == 10400
            && Enumerable.Range(FirstFamily, Count).All(i => distribution[i] == 350),
            "hand-drawn style retains 65% fine snow and distributes 35% equally over all sixteen drawings");
        check(Enumerable.Range(0, 1000).All(i =>
            OverlayWindow.SpriteFamily(SnowStyle.HandDrawn, i * .006)
            == OverlayWindow.SpriteFamily(SnowStyle.HandDrawn, i * .006 + Math.PI * 2)),
            "a snowflake's stable phase selects the same shape across complete phase turns");
        var json = System.Text.Json.JsonSerializer.Serialize(new SnowSettings { Style = SnowStyle.HandDrawn });
        check(System.Text.Json.JsonSerializer.Deserialize<SnowSettings>(json)?.Style == SnowStyle.HandDrawn,
            "the new hand-drawn style survives saving and loading without renumbering older styles");
        check(Enumerable.Range(0, Count).All(i =>
        {
            var source = MakeMask(14, i);
            double sum = source.Sum(a => (int)a);
            var shifted = OverlayWindow.ShiftMask(source, 14, .25, .75);
            return Math.Abs(shifted.Sum(a => (int)a) - sum) / sum < .005;
        }), "subpixel movement preserves drawn snowflake brightness without blinking");
        check(OverlayWindow.HandDrawnSizeIndex(2, SnowField.SpriteSizes) == 5
            && OverlayWindow.HandDrawnSizeIndex(3, SnowField.SpriteSizes) == 5
            && OverlayWindow.HandDrawnSizeIndex(6, SnowField.SpriteSizes) == 7,
            "sparse snowflake branches get display room independently of particle mass and collision radius");
        check(Enumerable.Range(0, 10).All(i => Tint(i) == Color.White)
            && Enumerable.Range(10, 6).All(i => Tint(i).B > Tint(i).R && Tint(i).R >= 170),
            "original snowflakes stay white and six new ice forms use pale ice blue");
        OverlayWindow.RunIceTintChecks(check);
    }

    internal static void Export(string directory)
    {
        Directory.CreateDirectory(directory);
        using var sheet = new Bitmap(880, 1110);
        using var g = Graphics.FromImage(sheet);
        g.Clear(Color.FromArgb(14, 27, 42));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var nameFont = new Font("Microsoft YaHei UI", 18, FontStyle.Regular, GraphicsUnit.Pixel);
        using var smallFont = new Font("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Pixel);
        using var titleFont = new Font("Microsoft YaHei UI", 22, FontStyle.Bold, GraphicsUnit.Pixel);
        using var text = new SolidBrush(Color.FromArgb(226, 244, 249));
        using var muted = new SolidBrush(Color.FromArgb(147, 179, 198));
        g.DrawString("雪花与冰晶 · 16 种形态", titleFont, text, 24, 16);
        using var format = new StringFormat { Alignment = StringAlignment.Center };
        for (int design = 0; design < Count; design++)
        {
            string stem = $"{design + 1:00}-{Names[design]}";
            using var ink = Draw(design);
            File.WriteAllText(Path.Combine(directory, stem + ".svg"),
                "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"-1.2 -1.2 2.4 2.4\" "
                + "width=\"128\" height=\"128\" stroke-linecap=\"round\" stroke-linejoin=\"round\">\n"
                + ink.Svg.ToString().Replace("white", $"#{Tint(design).R:X2}{Tint(design).G:X2}{Tint(design).B:X2}")
                + "</svg>\n", new UTF8Encoding(false));
            using var image = ToBitmap(MakeMask(128, design), 128, Tint(design));
            image.Save(Path.Combine(directory, stem + ".png"), ImageFormat.Png);
            int x = design % 4 * 220, y = 65 + design / 4 * 260;
            using var card = new SolidBrush(Color.FromArgb(24, 43, 61));
            using var path = WinterPalette.Round(new RectangleF(x + 10, y, 200, 246), 14);
            g.FillPath(card, path);
            g.DrawImageUnscaled(image, x + 46, y + 15);
            g.DrawString($"{design + 1:00}  {Names[design]}", nameFont, text,
                new RectangleF(x + 10, y + 151, 200, 28), format);
            int[] sizes = { 8, 10, 14, 20 };
            for (int i = 0; i < sizes.Length; i++)
            {
                int size = sizes[i];
                using var native = ToBitmap(MakeMask(size, design), size, Tint(design));
                int cx = x + 42 + i * 45;
                g.DrawImageUnscaled(native, cx - size / 2, y + 197 - size / 2);
                g.DrawString(size.ToString(), smallFont, muted,
                    new RectangleF(cx - 18, y + 216, 36, 20), format);
            }
        }
        sheet.Save(Path.Combine(directory, "snowflakes-review.png"), ImageFormat.Png);
        using var newForms = new Bitmap(660, 590);
        using var review = Graphics.FromImage(newForms);
        review.Clear(WinterPalette.Background);
        review.DrawString("新增冰晶 · 6 种形态", titleFont, text, 24, 16);
        for (int i = 0; i < 6; i++)
        {
            int design = i + 10;
            review.DrawImage(sheet, new Rectangle(i % 3 * 220, 65 + i / 3 * 260, 220, 246),
                new Rectangle(design % 4 * 220, 65 + design / 4 * 260, 220, 246), GraphicsUnit.Pixel);
        }
        newForms.Save(Path.Combine(directory, "ice-forms-review.png"), ImageFormat.Png);
    }
}
