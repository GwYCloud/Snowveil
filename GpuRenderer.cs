using System.Numerics;
using Vortice;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Direct2D1;
using Vortice.DirectComposition;
using Vortice.DXGI;
using Vortice.Mathematics;
using FeatureLevel = Vortice.Direct3D.FeatureLevel;

namespace ZenSnow;

/// <summary>Draw directly into a GPU composition surface; no desktop-sized CPU bitmap upload.</summary>
internal sealed class GpuRenderer : IDisposable
{
    private ID3D11Device? _d3d;
    private ID3D11DeviceContext? _immediate;
    private IDXGIDevice? _dxgi;
    private ID2D1Factory1? _factory;
    private ID2D1Device? _d2d;
    private IDCompositionDevice? _composition;
    private IDCompositionTarget? _target;
    private IDCompositionVisual? _visual;
    private IDCompositionSurface? _surface;
    private ID2D1SolidColorBrush? _brush;

    public GpuRenderer(IntPtr hwnd, int width, int height)
    {
        try
        {
            D3D11.D3D11CreateDevice(null, DriverType.Hardware,
                DeviceCreationFlags.BgraSupport,
                new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 },
                out _d3d, out _immediate).CheckError();
            _dxgi = _d3d!.QueryInterface<IDXGIDevice>();
            _factory = D2D1.D2D1CreateFactory<ID2D1Factory1>(FactoryType.MultiThreaded);
            _d2d = _factory.CreateDevice(_dxgi);

            // IMPORTANT: CreateDevice2 must receive the D2D device, not the DXGI device.
            // Otherwise BeginDraw<ID2D1DeviceContext> returns E_INVALIDARG.
            _composition = DComp.DCompositionCreateDevice2<IDCompositionDevice>(_d2d);
            _composition.CreateSurface((uint)width, (uint)height,
                Format.B8G8R8A8_UNorm, Vortice.DXGI.AlphaMode.Premultiplied,
                out _surface).CheckError();

            if (hwnd != IntPtr.Zero)
            {
                _composition.CreateTargetForHwnd(hwnd, true, out _target).CheckError();
                _composition.CreateVisual(out _visual).CheckError();
                _visual.SetContent(_surface).CheckError();
                _target.SetRoot(_visual).CheckError();
            }
            Draw(null);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Draw(SnowField? field)
    {
        var surface = _surface!;
        using var context = surface.BeginDraw<ID2D1DeviceContext>(null, out var offset);
        try
        {
            // BeginDraw has already started a D2D draw and selected the target.
            // Use physical pixels, and account for DComp's backing-store atlas offset.
            context.SetDpi(96, 96);
            context.Transform = Matrix3x2.CreateTranslation(offset.X, offset.Y);
            context.Clear(new Color4(0f, 0f, 0f, 0f));
            context.AntialiasMode = AntialiasMode.PerPrimitive;
            _brush ??= context.CreateSolidColorBrush(new Color4(1f, 1f, 1f, 1f));
            if (field == null) return;

            double opacity = field.Settings.Opacity;
            var sizes = SnowField.SpriteSizes;
            Span<RectangleF> pieces = stackalloc RectangleF[64];
            foreach (ref readonly var flake in field.Flakes)
            {
                if (flake.State is FlakeState.Settling or FlakeState.Inactive) continue;
                if ((uint)flake.SpriteIndex >= (uint)sizes.Length) continue;
                double alpha = flake.BaseAlpha * opacity;
                if (alpha < 0.005) continue;
                _brush.Color = new Color4(1f, 1f, 1f, (float)alpha);
                float radius = sizes[flake.SpriteIndex] * 0.5f;
                float cy = (float)flake.Y;
                var bounds = new RectangleF((float)flake.X - radius, cy - radius, radius * 2, radius * 2);
                int count = field.GetVisiblePieces(bounds, pieces, SnowField.SnowPlane(in flake));
                for (int i = 0; i < count; i++)
                {
                    var part = pieces[i];
                    context.PushAxisAlignedClip(new RawRectF(part.Left, part.Top, part.Right, part.Bottom), AntialiasMode.Aliased);
                    context.FillEllipse(new Ellipse(new Vector2((float)flake.X, cy),
                        radius, radius), _brush);
                    context.PopAxisAlignedClip();
                }
            }
            foreach (var support in field.Surfaces)
            {
                if (!support.Alive) continue;
                var heights = support.SnowHeights;
                for (int i = 0; i < heights.Length; i++)
                {
                    float height = heights[i];
                    if (height < 0.08f) continue;
                    float x = support.Left + i * Surface.SnowStep;
                    float width = Math.Min(Surface.SnowStep, support.Right - x);
                    if (width <= 0) continue;
                    _brush.Color = new Color4(0.95f, 0.98f, 1f, (float)opacity * support.SnowOpacities[i]);
                    var bounds = new RectangleF(x, support.Top - height - 0.5f, width, height);
                    int count = field.GetVisiblePieces(bounds, pieces, support);
                    for (int n = 0; n < count; n++)
                    {
                        var part = pieces[n];
                        context.FillRectangle(new RawRectF(part.Left, part.Top, part.Right, part.Bottom), _brush);
                    }
                }
            }
        }
        finally
        {
            surface.EndDraw().CheckError();
            _composition!.Commit().CheckError();
        }
    }

    public void Dispose()
    {
        _brush?.Dispose();
        _visual?.Dispose();
        _target?.Dispose();
        _surface?.Dispose();
        _composition?.Dispose();
        _d2d?.Dispose();
        _factory?.Dispose();
        _dxgi?.Dispose();
        _immediate?.Dispose();
        _d3d?.Dispose();
    }
}
