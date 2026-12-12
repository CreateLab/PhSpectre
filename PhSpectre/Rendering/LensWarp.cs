using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

public sealed class LensWarp : IEquatable<LensWarp>
{
    public const float MaxDistortion = 100f;
    public const float MaxKeystone = 100f;
    private const double RadialRange = 0.3;
    private const double KeystoneRange = 0.4;
    private const int EdgeSamples = 48;

    private readonly int _width, _height;
    private readonly double _radius, _horizontal, _vertical, _scale;
    private readonly Radial _radial;

    public static LensWarp None { get; } = new(0, 0, default, 0, 0, 0);

    public bool IsIdentity => _radial.IsZero && _horizontal == 0 && _vertical == 0;

    private readonly record struct Radial(double C1, double C2, double C3, double C4)
    {
        public bool IsZero => C1 == 0 && C2 == 0 && C3 == 0 && C4 == 0;
        public double Gain(double r) => 1 + r * (C1 + r * (C2 + r * (C3 + r * C4)));
    }

    private LensWarp(int width, int height, Radial radial, double horizontal, double vertical, double scale)
    {
        (_width, _height, _radial, _horizontal, _vertical, _scale) = (width, height, radial, horizontal, vertical, scale);
        _radius = Math.Sqrt((double)width * width + (double)height * height) / 2;
    }

    public static LensWarp For(PhotoAdjust adjust, int width, int height)
    {
        var a = adjust.Normalized();
        if (!a.HasLens || width < 1 || height < 1) return None;
        var p = a.Profile;
        var radial = new Radial(p?.R1 ?? 0, -a.Distortion / 100.0 * RadialRange + (p?.R2 ?? 0), p?.R3 ?? 0, p?.R4 ?? 0);
        var warp = new LensWarp(width, height, radial, a.KeystoneH / 100.0 * KeystoneRange, a.KeystoneV / 100.0 * KeystoneRange, 1);
        return new LensWarp(width, height, radial, warp._horizontal, warp._vertical, warp.FitScale());
    }

    public bool Equals(LensWarp? other) => other is not null && (_width, _height, _radial, _horizontal, _vertical, _scale)
        == (other._width, other._height, other._radial, other._horizontal, other._vertical, other._scale);

    public override bool Equals(object? obj) => Equals(obj as LensWarp);

    public override int GetHashCode() => HashCode.Combine(_width, _height, _radial, _horizontal, _vertical, _scale);

    // The smallest corrected-space box that holds a source-space box; the edges bend, so they are walked, not just the corners.
    public RectangleF ToCorrected(RectangleF source)
    {
        if (IsIdentity || source.IsEmpty) return source;
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        for (int i = 0; i <= EdgeSamples; i++)
        {
            double t = (double)i / EdgeSamples;
            foreach (var (u, v) in new[] { (source.Left + t * source.Width, (double)source.Top), (source.Left + t * source.Width, (double)source.Bottom),
                         ((double)source.Left, source.Top + t * source.Height), ((double)source.Right, source.Top + t * source.Height) })
            {
                var (cu, cv) = ToCorrected(u, v);
                (left, right) = (Math.Min(left, cu), Math.Max(right, cu));
                (top, bottom) = (Math.Min(top, cv), Math.Max(bottom, cv));
            }
        }
        const double pad = 0.002;
        return RectangleF.FromLTRB((float)(left - pad), (float)(top - pad), (float)(right + pad), (float)(bottom + pad));
    }

    public (double U, double V) ToSource(double u, double v)
    {
        if (IsIdentity) return (u, v);
        var (x, y) = Raw((u - 0.5) * _width / _radius * _scale, (v - 0.5) * _height / _radius * _scale);
        return (x * _radius / _width + 0.5, y * _radius / _height + 0.5);
    }

    public (double U, double V) ToCorrected(double u, double v)
    {
        if (IsIdentity) return (u, v);
        double cu = u, cv = v;
        const double step = 1e-5;
        for (int i = 0; i < 12; i++)
        {
            var (fu, fv) = ToSource(cu, cv);
            double eu = fu - u, ev = fv - v;
            if (eu * eu + ev * ev < 1e-20) break;
            var (au, av) = ToSource(cu + step, cv);
            var (bu, bv) = ToSource(cu, cv + step);
            double a = (au - fu) / step, c = (av - fv) / step, b = (bu - fu) / step, d = (bv - fv) / step;
            double det = a * d - b * c;
            if (Math.Abs(det) < 1e-12) break;
            cu -= (d * eu - b * ev) / det;
            cv -= (a * ev - c * eu) / det;
        }
        return (cu, cv);
    }

    public Image<Rgb24> Apply(Image<Rgb24> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var result = new Image<Rgb24>(source.Width, source.Height);
        int w = source.Width, h = source.Height;
        Parallel.For(0, h, y =>
        {
            var row = result.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < w; x++)
            {
                var (u, v) = ToSource((x + 0.5) / w, (y + 0.5) / h);
                row[x] = PhotoPart.Cubic(source, u * w - 0.5, v * h - 0.5);
            }
        });
        return result;
    }

    private (double X, double Y) Raw(double x, double y)
    {
        double d = 1 + _horizontal * x + _vertical * y;
        double px = x / d, py = y / d;
        double f = _radial.Gain(Math.Sqrt(px * px + py * py));
        return (px * f, py * f);
    }

    private double FitScale()
    {
        double hx = _width / 2.0 / _radius, hy = _height / 2.0 / _radius;
        if (Inside(1)) return 1;
        double low = 0.2, high = 1;
        for (int i = 0; i < 30; i++)
        {
            double mid = (low + high) / 2;
            if (Inside(mid)) low = mid; else high = mid;
        }
        return low;

        bool Inside(double s)
        {
            for (int i = 0; i <= EdgeSamples; i++)
            {
                double t = (double)i / EdgeSamples * 2 - 1;
                foreach (var (x, y) in new[] { (t * hx, -hy), (t * hx, hy), (-hx, t * hy), (hx, t * hy) })
                {
                    var (sx, sy) = Raw(x * s, y * s);
                    if (Math.Abs(sx) > hx + 1e-9 || Math.Abs(sy) > hy + 1e-9) return false;
                }
            }
            return true;
        }
    }
}
