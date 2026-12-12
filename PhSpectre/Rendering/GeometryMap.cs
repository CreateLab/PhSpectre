using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Rendering;

internal readonly record struct GeometryPlan(int Width, int Height, int CropWidth, int CropHeight, double Dx, double Dy,
    float Angle, Rectangle? Region)
{
    private const int RegionPad = 4;
    private const double LevelSlack = 1e-6;
    private const double RotatedMargin = 1;
    private const int BisectSteps = 24;

    public static GeometryPlan For(PhotoAdjust a, int sourceW, int sourceH)
    {
        int w = a.Quarter % 2 == 1 ? sourceH : sourceW;
        int h = a.Quarter % 2 == 1 ? sourceW : sourceH;
        var (cw, ch) = CropSize(w, h, a);
        var (dx, dy) = FitOffset(w, h, cw, ch, a.Straighten, a.PanX * cw, a.PanY * ch);
        Rectangle? region = null;
        if (a.Straighten != 0f)
        {
            var (cos, sin) = Turn(a.Straighten);
            var (sx, sy) = Centre(w, h, dx, dy, cos, sin);
            double bw = cw * Math.Abs(cos) + ch * Math.Abs(sin), bh = cw * Math.Abs(sin) + ch * Math.Abs(cos);
            int hw = (int)Math.Ceiling(bw / 2) + RegionPad, hh = (int)Math.Ceiling(bh / 2) + RegionPad;
            var around = new Rectangle((int)Math.Round(sx) - hw, (int)Math.Round(sy) - hh, hw * 2, hh * 2);
            if (around.X >= 0 && around.Y >= 0 && around.Right <= w && around.Bottom <= h && (around.Width < w || around.Height < h))
                region = around;
        }
        return new GeometryPlan(w, h, cw, ch, dx, dy, a.Straighten, region);
    }

    public Rectangle CropOf(int canvasW, int canvasH)
    {
        double ox = Dx, oy = Dy;
        if (Region is { } region)
        {
            var (cos, sin) = Turn(Angle);
            var (sx, sy) = Centre(Width, Height, Dx, Dy, cos, sin);
            double px = region.X + region.Width / 2, py = region.Y + region.Height / 2;
            ox = (sx - px) * cos - (sy - py) * sin;
            oy = (sx - px) * sin + (sy - py) * cos;
        }
        int x = Math.Clamp((int)Math.Round((canvasW - CropWidth) / 2.0 + ox), 0, Math.Max(0, canvasW - CropWidth));
        int y = Math.Clamp((int)Math.Round((canvasH - CropHeight) / 2.0 + oy), 0, Math.Max(0, canvasH - CropHeight));
        return new Rectangle(x, y, Math.Min(CropWidth, canvasW - x), Math.Min(CropHeight, canvasH - y));
    }

    private static (double Cos, double Sin) Turn(float degrees)
    {
        double t = degrees * Math.PI / 180.0;
        return (Math.Cos(t), Math.Sin(t));
    }

    private static (double X, double Y) Centre(int w, int h, double dx, double dy, double cos, double sin) =>
        (w / 2.0 + dx * cos + dy * sin, h / 2.0 - dx * sin + dy * cos);

    public static (double, double) FitOffset(int w, int h, int cw, int ch, float degrees, double dx, double dy)
    {
        if (dx == 0 && dy == 0) return (0, 0);
        var (cos, sin) = Turn(degrees);
        double tolerance = degrees == 0f ? LevelSlack : -RotatedMargin;
        bool Fits(double x, double y)
        {
            double ex = Math.Abs(x * cos + y * sin) + cw / 2.0 * Math.Abs(cos) + ch / 2.0 * Math.Abs(sin);
            double ey = Math.Abs(-x * sin + y * cos) + cw / 2.0 * Math.Abs(sin) + ch / 2.0 * Math.Abs(cos);
            return ex <= w / 2.0 + tolerance && ey <= h / 2.0 + tolerance;
        }
        double Reach(double x, double y)
        {
            if (Fits(x, y)) return 1;
            double lo = 0, hi = 1;
            for (int i = 0; i < BisectSteps; i++) { double mid = (lo + hi) / 2; if (Fits(x * mid, y * mid)) lo = mid; else hi = mid; }
            return lo;
        }
        double px = dx * Reach(dx, 0), py = dy * Reach(0, dy);
        double both = Reach(px, py);
        return (px * both + 0.0, py * both + 0.0);
    }

    public static (int, int) CropSize(int w, int h, PhotoAdjust a)
    {
        double r = a.Aspect ?? (double)w / h;
        var (cos, sin) = Turn(Math.Abs(a.Straighten));
        double ch = Math.Min(h / (r * sin + cos), w / (r * cos + sin));
        ch /= a.Zoom;
        int outH = Math.Max(1, (int)Math.Floor(ch));
        int outW = Math.Max(1, (int)Math.Floor(ch * r));
        return (Math.Min(outW, w), Math.Min(outH, h));
    }
}

public readonly record struct GeometryMap
{
    private readonly double _ux, _uy, _u0, _vx, _vy, _v0;

    private GeometryMap(int width, int height, int sourceWidth, int sourceHeight,
        double ux, double uy, double u0, double vx, double vy, double v0)
    {
        (Width, Height, SourceWidth, SourceHeight) = (width, height, sourceWidth, sourceHeight);
        (_ux, _uy, _u0, _vx, _vy, _v0) = (ux, uy, u0, vx, vy, v0);
    }

    public int Width { get; }
    public int Height { get; }
    public int SourceWidth { get; }
    public int SourceHeight { get; }

    private readonly LensWarp? _lens;

    // ToSource gives lens-corrected positions; this turns them into positions in the photo as decoded.
    public LensWarp Lens { get => _lens ?? LensWarp.None; private init => _lens = value; }

    public static GeometryMap Identity(int width, int height) =>
        new(width, height, width, height, 1.0 / width, 0, 0, 0, 1.0 / height, 0);

    public static GeometryMap For(PhotoAdjust adjust, int sourceW, int sourceH)
    {
        ArgumentNullException.ThrowIfNull(adjust);
        var a = adjust.Normalized();
        var lens = LensWarp.For(a, sourceW, sourceH);
        if (!a.HasGeometry) return Identity(sourceW, sourceH) with { Lens = lens };
        var plan = GeometryPlan.For(a, sourceW, sourceH);

        var input = plan.Region ?? new Rectangle(0, 0, plan.Width, plan.Height);
        var canvas = input.Size;
        if (a.Straighten != 0f)
            canvas = new AffineTransformBuilder().AppendRotationDegrees(a.Straighten)
                .GetTransformedSize(new Rectangle(0, 0, input.Width, input.Height));
        var crop = plan.CropOf(canvas.Width, canvas.Height);

        double t = a.Straighten * Math.PI / 180.0, cos = Math.Cos(t), sin = Math.Sin(t);
        double qx = crop.X - canvas.Width / 2.0, qy = crop.Y - canvas.Height / 2.0;
        double xx = cos, xy = sin, x0 = input.X + input.Width / 2.0 + qx * cos + qy * sin;
        double yx = -sin, yy = cos, y0 = input.Y + input.Height / 2.0 - qx * sin + qy * cos;

        double w = plan.Width, h = plan.Height;
        GeometryMap map = a.Quarter switch
        {
            1 => new(crop.Width, crop.Height, sourceW, sourceH, yx / h, yy / h, y0 / h, -xx / w, -xy / w, 1 - x0 / w),
            2 => new(crop.Width, crop.Height, sourceW, sourceH, -xx / w, -xy / w, 1 - x0 / w, -yx / h, -yy / h, 1 - y0 / h),
            3 => new(crop.Width, crop.Height, sourceW, sourceH, -yx / h, -yy / h, 1 - y0 / h, xx / w, xy / w, x0 / w),
            _ => new(crop.Width, crop.Height, sourceW, sourceH, xx / w, xy / w, x0 / w, yx / h, yy / h, y0 / h)
        };
        return map.Mirrored(a.FlipHorizontal, a.FlipVertical) with { Lens = lens };
    }

    private GeometryMap Mirrored(bool horizontal, bool vertical)
    {
        var (u0, v0) = ToSource(horizontal ? Width : 0, vertical ? Height : 0);
        double x = horizontal ? -1 : 1, y = vertical ? -1 : 1;
        return new(Width, Height, SourceWidth, SourceHeight, _ux * x, _uy * y, u0, _vx * x, _vy * y, v0);
    }

    public (double U, double V) ToSource(double x, double y) => (_ux * x + _uy * y + _u0, _vx * x + _vy * y + _v0);

    public (double X, double Y) ToOutput(double u, double v)
    {
        double det = _ux * _vy - _uy * _vx, du = u - _u0, dv = v - _v0;
        return ((_vy * du - _uy * dv) / det, (_ux * dv - _vx * du) / det);
    }

    public GeometryMap Part(Rectangle output)
    {
        var (u0, v0) = ToSource(output.X, output.Y);
        return new GeometryMap(output.Width, output.Height, SourceWidth, SourceHeight, _ux, _uy, u0, _vx, _vy, v0) { Lens = Lens };
    }
}
