namespace ZenSnow;

internal sealed partial class OverlayWindow
{
    internal static unsafe void RunRenderOptimizationChecks(Action<bool, string> check)
    {
        // Compare complete premultiplied pixels against the previous loops,
        // including fractional clips, negative origins and scaled artwork.
        const int width = 48, height = 40;
        uint[] expected = new uint[width * height], actual = new uint[width * height];
        var random = new Random(1212);
        bool identical = true;
        for (int sample = 0; sample < 400; sample++)
        {
            int size = sample % 3 switch { 0 => 6, 1 => 15, _ => 29 };
            byte[] mask = new byte[size * size];
            random.NextBytes(mask);
            int x0 = random.Next(-size, width), y0 = random.Next(-size, height);
            float left = random.Next(-10, width) + 0.25f;
            float top = random.Next(-10, height) + 0.75f;
            var clip = new RectangleF(left, top, random.Next(1, width), random.Next(1, height));
            Color tint = SnowflakeArtwork.Tint(sample % SnowflakeArtwork.Count);
            double opacity = random.NextDouble();
            for (int i = 0; i < actual.Length; i++)
                actual[i] = expected[i] = (uint)random.NextInt64(0, (long)uint.MaxValue + 1);
            fixed (uint* oldPixels = expected, newPixels = actual)
            {
                ReferenceBlend(oldPixels, width, height, x0, y0, mask, size, size, opacity, clip, tint, false);
                BlendSprite(newPixels, width, height, x0, y0, mask, size, opacity, clip, tint);
            }
            identical &= actual.AsSpan().SequenceEqual(expected);
            int scaledSize = size + 7;
            fixed (uint* oldPixels = expected, newPixels = actual)
            {
                ReferenceBlend(oldPixels, width, height, x0, y0, mask, size, scaledSize, opacity, clip, tint, true);
                BlendScaledSprite(newPixels, width, height, x0, y0, mask, size, scaledSize, opacity, clip, tint);
            }
            identical &= actual.AsSpan().SequenceEqual(expected);
        }
        check(identical, "optimized normal and scaled blending match legacy pixels in 400 clipped scenarios");

        Array.Fill(actual, uint.MaxValue);
        fixed (uint* pixels = actual)
            ClearRect(pixels, width, height, new FlakeRect(12, 8, 3, 24));
        check(actual.Count(p => p == 0) == 72
            && actual[8 * width + 15] == uint.MaxValue,
            "a 3 by 24 snow column clears 72 pixels instead of a 576-pixel square");
        fixed (uint* pixels = actual)
            ClearRect(pixels, width, height, new FlakeRect(-2, -3, 4, 5));
        check(actual[0] == 0 && actual[width + 1] == 0 && actual[2] == uint.MaxValue,
            "rectangular clearing clips safely at negative display coordinates");

        using var field = new SnowField(new SnowSettings(), IntPtr.Zero);
        using var overlay = new OverlayWindow(field);
        check(overlay._smoothSprites.All(mask => mask == null),
            "startup does not allocate unused rotation and subpixel masks");
        bool masksMatch = true;
        for (int family = 0; family < SnowflakeArtwork.FamilyCount; family++)
        for (int rotation = 0; rotation < SpriteRotations; rotation++)
        {
            const int index = 5;
            int size = overlay._spriteSizes[index];
            byte[] source = overlay._sprites[family * overlay._spriteSizes.Length + index];
            if (family != 0 && rotation != 0)
                source = RotateMask(source, size, rotation * 2 * Math.PI / SpriteRotations);
            foreach (int phase in new[] { 0, 5, 15 })
            {
                byte[] reference = ShiftMask(source, size,
                    phase % SubpixelPhases / (double)SubpixelPhases,
                    phase / SubpixelPhases / (double)SubpixelPhases);
                byte[] cached = overlay.GetSmoothSprite(family, rotation, phase, index);
                masksMatch &= reference.AsSpan().SequenceEqual(cached)
                    && ReferenceEquals(cached, overlay.GetSmoothSprite(family, rotation, phase, index));
            }
        }
        check(masksMatch, "on-demand masks preserve all 19 shapes, 12 rotations and sampled quarter-pixel phases exactly");
        check(ReferenceEquals(overlay.GetSmoothSprite(0, 0, 5, 5), overlay.GetSmoothSprite(0, 11, 5, 5)),
            "round grains share one rotation cache without changing their appearance");
        long usedBytes = overlay._smoothSprites.Where(mask => mask != null).Sum(mask => (long)mask.Length);
        long eagerBytes = (1 + (SnowflakeArtwork.FamilyCount - 1) * SpriteRotations)
            * SubpixelPhases * SubpixelPhases
            * overlay._spriteSizes.Sum(size => (long)(size + 1) * (size + 1));
        check(usedBytes < eagerBytes / 10,
            "the sampled mask cache uses under one tenth of the previous eager mask storage");
        Log.Info($"RENDER CACHE CHECK: sampledBytes={usedBytes}; eagerBytes={eagerBytes}; pixelComparisons=800");
    }

    private static unsafe void ReferenceBlend(uint* dst, int width, int height, int x0, int y0,
        byte[] mask, int size, int targetSize, double opacity, RectangleF clip, Color tint, bool scaled)
    {
        for (int sy = 0; sy < size; sy++)
        for (int sx = 0; sx < size; sx++)
        {
            int a = (int)(mask[sy * size + sx] * opacity);
            if (a == 0) continue;
            int left = x0 + (scaled ? sx * targetSize / size : sx);
            int right = x0 + (scaled ? (sx + 1) * targetSize / size : sx + 1);
            int top = y0 + (scaled ? sy * targetSize / size : sy);
            int bottom = y0 + (scaled ? (sy + 1) * targetSize / size : sy + 1);
            for (int y = Math.Max(0, top); y < Math.Min(height, bottom); y++)
            for (int x = Math.Max(0, left); x < Math.Min(width, right); x++)
            {
                if (x < clip.Left || x >= clip.Right || y < clip.Top || y >= clip.Bottom) continue;
                uint inverse = (uint)(255 - a), alpha = (uint)a, old = dst[y * width + x];
                uint b = (old & 255) * inverse / 255 + alpha * tint.B / 255;
                uint g = ((old >> 8) & 255) * inverse / 255 + alpha * tint.G / 255;
                uint r = ((old >> 16) & 255) * inverse / 255 + alpha * tint.R / 255;
                uint resultAlpha = ((old >> 24) & 255) * inverse / 255 + alpha;
                dst[y * width + x] = resultAlpha << 24 | r << 16 | g << 8 | b;
            }
        }
    }
}
