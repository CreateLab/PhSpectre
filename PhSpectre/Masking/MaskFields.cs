using SixLabors.ImageSharp;

namespace PhSpectre.Masking;

public interface IMaskMaps
{
    // Null while the map is not available; an empty raster means nothing was found.
    SourceRaster? Raster(MaskComponent component);
}

public sealed class SourceRaster
{
    private readonly byte[] _values;

    public int Width { get; }
    public int Height { get; }
    public RectangleF Region { get; }
    public RectangleF Bounds { get; }

    public SourceRaster(byte[] values, int width, int height, RectangleF? region = null)
    {
        if (width <= 0 || height <= 0 || values.Length != width * height)
            throw new ArgumentException("The raster does not match its size.", nameof(values));
        _values = values;
        (Width, Height) = (width, height);
        Region = region ?? new RectangleF(0, 0, 1, 1);
        Bounds = Painted();
    }

    public static SourceRaster Nothing { get; } = new([0], 1, 1);

    public float At(double u, double v)
    {
        double x = (u - Region.X) / Region.Width, y = (v - Region.Y) / Region.Height;
        if (x < 0 || y < 0 || x > 1 || y > 1) return 0f;
        return Bilinear.Sample(_values, Width, Height, x, y) / 255f;
    }

    private RectangleF Painted()
    {
        int left = Width, top = Height, right = -1, bottom = -1;
        for (int y = 0; y < Height; y++)
        {
            var row = _values.AsSpan(y * Width, Width);
            int first = row.IndexOfAnyExcept((byte)0);
            if (first < 0) continue;
            left = Math.Min(left, first);
            right = Math.Max(right, row.LastIndexOfAnyExcept((byte)0));
            top = Math.Min(top, y);
            bottom = y;
        }
        if (right < 0) return RectangleF.Empty;
        return RectangleF.FromLTRB(
            Region.X + Region.Width * Math.Max(0, left - 1) / Width, Region.Y + Region.Height * Math.Max(0, top - 1) / Height,
            Region.X + Region.Width * Math.Min(Width, right + 2) / Width, Region.Y + Region.Height * Math.Min(Height, bottom + 2) / Height);
    }
}

internal static class Bilinear
{
    public static float Sample(byte[] values, int w, int h, double u, double v)
    {
        double fx = Math.Clamp(u * w - 0.5, 0, w - 1), fy = Math.Clamp(v * h - 0.5, 0, h - 1);
        int x0 = (int)fx, y0 = (int)fy;
        int x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
        float tx = (float)(fx - x0), ty = (float)(fy - y0);
        float top = values[y0 * w + x0] + (values[y0 * w + x1] - values[y0 * w + x0]) * tx;
        float bottom = values[y1 * w + x0] + (values[y1 * w + x1] - values[y1 * w + x0]) * tx;
        return top + (bottom - top) * ty;
    }
}

// Evaluates one component along a row of source positions that advance by a fixed step.
internal abstract class MaskField
{
    public abstract RectangleF Bounds { get; }

    public abstract void Row(double u, double v, double du, double dv, Span<float> into);

    protected static readonly RectangleF Everything = new(0, 0, 1, 1);
}

internal sealed class RadialField(RadialComponent c, int sourceW, int sourceH) : MaskField
{
    private readonly double _across = (double)sourceW / Math.Max(sourceW, sourceH);
    private readonly double _down = (double)sourceH / Math.Max(sourceW, sourceH);

    public override RectangleF Bounds
    {
        get
        {
            float r = Math.Max(c.Rx, c.Ry);
            return RectangleF.FromLTRB(c.Cx - (float)(r / _across), c.Cy - (float)(r / _down),
                c.Cx + (float)(r / _across), c.Cy + (float)(r / _down));
        }
    }

    public override void Row(double u, double v, double du, double dv, Span<float> into)
    {
        double angle = c.Angle * Math.PI / 180.0, cos = Math.Cos(angle), sin = Math.Sin(angle);
        float inner = 1f - c.Feather / 100f;
        for (int i = 0; i < into.Length; i++, u += du, v += dv)
        {
            double x = (u - c.Cx) * _across, y = (v - c.Cy) * _down;
            double a = (x * cos + y * sin) / c.Rx, b = (y * cos - x * sin) / c.Ry;
            float r = (float)Math.Sqrt(a * a + b * b);
            into[i] = r <= inner ? 1f : r >= 1f ? 0f : 1f - Rendering.ToneMath.Smooth(inner, 1f, r);
        }
    }
}

internal sealed class LinearField(LinearComponent c, int sourceW, int sourceH) : MaskField
{
    private readonly double _across = (double)sourceW / Math.Max(sourceW, sourceH);
    private readonly double _down = (double)sourceH / Math.Max(sourceW, sourceH);

    public override RectangleF Bounds => Everything;

    public override void Row(double u, double v, double du, double dv, Span<float> into)
    {
        double dx = (c.X1 - c.X0) * _across, dy = (c.Y1 - c.Y0) * _down;
        double length = Math.Max(dx * dx + dy * dy, 1e-12);
        for (int i = 0; i < into.Length; i++, u += du, v += dv)
        {
            double t = ((u - c.X0) * _across * dx + (v - c.Y0) * _down * dy) / length;
            into[i] = 1f - Rendering.ToneMath.Smooth(0f, 1f, (float)t);
        }
    }
}

// AI rasters are made from the photo as decoded, while masks are placed on the lens-corrected picture.
internal sealed class RasterField(SourceRaster raster, Rendering.LensWarp lens) : MaskField
{
    public override RectangleF Bounds { get; } = lens.ToCorrected(raster.Bounds);

    public override void Row(double u, double v, double du, double dv, Span<float> into)
    {
        if (lens.IsIdentity)
        {
            for (int i = 0; i < into.Length; i++, u += du, v += dv) into[i] = raster.At(u, v);
            return;
        }
        for (int i = 0; i < into.Length; i++, u += du, v += dv)
        {
            var (su, sv) = lens.ToSource(u, v);
            into[i] = raster.At(su, sv);
        }
    }
}

internal sealed class BrushField(BrushGrid grid) : MaskField
{
    public override RectangleF Bounds => grid.Bounds;

    public override void Row(double u, double v, double du, double dv, Span<float> into)
    {
        for (int i = 0; i < into.Length; i++, u += du, v += dv) into[i] = grid.At(u, v);
    }
}
