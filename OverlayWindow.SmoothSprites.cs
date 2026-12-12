namespace ZenSnow;

internal sealed partial class OverlayWindow
{
    internal static unsafe void RunIceTintChecks(Action<bool, string> check)
    {
        byte[] mask = { 255, 128, 0, 255 };
        uint* target = stackalloc uint[4];
        for (int i = 0; i < 4; i++) target[i] = 0;
        var tint = SnowflakeArtwork.Tint(10);
        BlendSprite(target, 2, 2, 0, 0, mask, 2, .5, new RectangleF(0, 0, 2, 2), tint);
        uint expected = (127u << 24) | (127u * tint.R / 255 << 16)
            | (127u * tint.G / 255 << 8) | (127u * tint.B / 255);
        check(target[0] == expected && target[2] == 0
            && (target[1] & 255) > ((target[1] >> 16) & 255),
            "production blending preserves the new ice-blue tint and premultiplied transparency");
        for (int i = 0; i < 4; i++) target[i] = 0;
        BlendSprite(target, 2, 2, 0, 0, mask, 2, 1, new RectangleF(0, 0, 1, 2));
        check(target[0] == 0xFFFFFFFF && target[1] == 0 && target[3] == 0,
            "legacy white sprites remain white and tinted blending respects visibility clipping");
    }

    private int SmoothSpriteIndex(int shape, int rotation, int phase, int sizeIndex) =>
        ((shape * SpriteRotations + rotation) * SubpixelPhases * SubpixelPhases + phase) * _spriteSizes.Length + sizeIndex;

    private byte[][] MakeSmoothSpriteCache()
    {
        // Keep the identical 12 rotations and quarter-pixel masks, but do not
        // materialize every possible shape/size/rotation at startup. Most
        // settings use a small fraction of this cross product. Cache entries
        // are owned exclusively by the render thread after initial startup.
        return new byte[SnowflakeArtwork.FamilyCount * SpriteRotations * SubpixelPhases * SubpixelPhases * _spriteSizes.Length][];
    }

    private byte[] GetSmoothSprite(int shape, int rotation, int phase, int sizeIndex)
    {
        if (shape == 0) rotation = 0;
        int cacheIndex = SmoothSpriteIndex(shape, rotation, phase, sizeIndex);
        if (_smoothSprites[cacheIndex] is { } cached) return cached;
        int size = _spriteSizes[sizeIndex];
        byte[] source = _sprites[shape * _spriteSizes.Length + sizeIndex];
        if (rotation != 0)
            source = RotateMask(source, size, rotation * 2 * Math.PI / SpriteRotations);
        byte[] mask = ShiftMask(source, size,
            phase % SubpixelPhases / (double)SubpixelPhases,
            phase / SubpixelPhases / (double)SubpixelPhases);
        _smoothSprites[cacheIndex] = mask;
        return mask;
    }

    private static double SampleMask(byte[] mask, int size, double x, double y)
    {
        int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
        double fx = x - ix, fy = y - iy;
        double At(int px, int py) => (uint)px < size && (uint)py < size ? mask[py * size + px] : 0;
        return (At(ix, iy) * (1 - fx) + At(ix + 1, iy) * fx) * (1 - fy)
            + (At(ix, iy + 1) * (1 - fx) + At(ix + 1, iy + 1) * fx) * fy;
    }

    internal static byte[] ShiftMask(byte[] mask, int size, double dx, double dy)
    {
        var shifted = new byte[(size + 1) * (size + 1)];
        for (int y = 0; y <= size; y++)
        for (int x = 0; x <= size; x++)
            shifted[y * (size + 1) + x] = (byte)Math.Clamp((int)Math.Round(SampleMask(mask, size, x - dx, y - dy)), 0, 255);
        return shifted;
    }

    private static byte[] RotateMask(byte[] mask, int size, double angle)
    {
        var rotated = new byte[size * size];
        double c = Math.Cos(angle), s = Math.Sin(angle), center = (size - 1) * 0.5;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            double dx = x - center, dy = y - center;
            rotated[y * size + x] = (byte)Math.Clamp((int)Math.Round(SampleMask(mask, size,
                dx * c + dy * s + center, -dx * s + dy * c + center)), 0, 255);
        }
        return rotated;
    }

    private unsafe void DrawSnowSprite(uint* dst, int width, int height, double x, double y,
        int index, int family, int rotation, double alpha, Span<RectangleF> pieces, Surface? foregroundPlane)
    {
        int size = _spriteSizes[index];
        double ox = x * RenderScale - size * 0.5, oy = y * RenderScale - size * 0.5;
        int ix = (int)Math.Floor(ox), iy = (int)Math.Floor(oy);
        int px = (int)Math.Round((ox - ix) * SubpixelPhases), py = (int)Math.Round((oy - iy) * SubpixelPhases);
        if (px == SubpixelPhases) { ix++; px = 0; }
        if (py == SubpixelPhases) { iy++; py = 0; }
        int phase = py * SubpixelPhases + px;
        int padded = size + 1;
        // Clear the entire prior sprite footprint on the next frame, even
        // where this frame's mask is clipped behind an opaque window.
        _lastRects.Add(new FlakeRect(ix, iy, padded, padded));
        int count = _field.GetVisiblePieces(new RectangleF(ix, iy, padded, padded), pieces, foregroundPlane);
        if (count == 0) return;
        int sourceIndex = index;
        if (family >= SnowflakeArtwork.FirstFamily && _field.Settings.ArtworkResolution < 100)
        {
            double target = size * Math.Clamp(_field.Settings.ArtworkResolution, 25, 100) / 100.0;
            sourceIndex = 0;
            for (int i = 1; i < _spriteSizes.Length; i++)
                if (Math.Abs(_spriteSizes[i] - target) < Math.Abs(_spriteSizes[sourceIndex] - target))
                    sourceIndex = i;
        }
        byte[] sprite = GetSmoothSprite(family, rotation, phase, sourceIndex);
        Color tint = SnowflakeArtwork.Tint(family - SnowflakeArtwork.FirstFamily);
        for (int n = 0; n < count; n++)
        {
            RectangleF part = pieces[n];
            int left = Math.Max(0, (int)Math.Ceiling(part.Left));
            int top = Math.Max(0, (int)Math.Ceiling(part.Top));
            int right = Math.Min(width, (int)Math.Ceiling(part.Right));
            int bottom = Math.Min(height, (int)Math.Ceiling(part.Bottom));
            if (left >= right || top >= bottom) continue;
            if (sourceIndex == index)
                BlendSprite(dst, width, height, ix, iy, sprite, padded, alpha, part, tint);
            else
                BlendScaledSprite(dst, width, height, ix, iy, sprite, _spriteSizes[sourceIndex] + 1,
                    padded, alpha, part, tint);
        }
    }

    private static unsafe void BlendScaledSprite(uint* dst, int width, int height, int x0, int y0,
        byte[] source, int sourceSize, int targetSize, double opacity, RectangleF clip, Color tint)
    {
        // Visit the smaller mask once per source pixel and expand only its
        // non-transparent cells. The display footprint stays unchanged.
        int clipLeft = Math.Max(0, (int)Math.Ceiling(clip.Left));
        int clipTop = Math.Max(0, (int)Math.Ceiling(clip.Top));
        int clipRight = Math.Min(width, (int)Math.Ceiling(clip.Right));
        int clipBottom = Math.Min(height, (int)Math.Ceiling(clip.Bottom));
        if (clipLeft >= clipRight || clipTop >= clipBottom) return;
        for (int sy = 0; sy < sourceSize; sy++)
        for (int sx = 0; sx < sourceSize; sx++)
        {
            int alpha = (int)(source[sy * sourceSize + sx] * opacity);
            if (alpha == 0) continue;
            int xStart = x0 + sx * targetSize / sourceSize;
            int xEnd = x0 + (sx + 1) * targetSize / sourceSize;
            int yStart = y0 + sy * targetSize / sourceSize;
            int yEnd = y0 + (sy + 1) * targetSize / sourceSize;
            xStart = Math.Max(xStart, clipLeft);
            xEnd = Math.Min(xEnd, clipRight);
            yStart = Math.Max(yStart, clipTop);
            yEnd = Math.Min(yEnd, clipBottom);
            if (xStart >= xEnd || yStart >= yEnd) continue;
            uint inverse = (uint)(255 - alpha), a = (uint)alpha;
            for (int y = yStart; y < yEnd; y++)
            {
                uint* row = dst + (long)y * width;
                for (int x = xStart; x < xEnd; x++)
                {
                    uint old = row[x];
                    uint blue = (old & 255) * inverse / 255 + a * tint.B / 255;
                    uint green = ((old >> 8) & 255) * inverse / 255 + a * tint.G / 255;
                    uint red = ((old >> 16) & 255) * inverse / 255 + a * tint.R / 255;
                    uint outAlpha = ((old >> 24) & 255) * inverse / 255 + a;
                    row[x] = (outAlpha << 24) | (red << 16) | (green << 8) | blue;
                }
            }
        }
    }
}
