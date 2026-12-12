using System.Numerics;
using System.Text.Json.Serialization;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

public sealed record HealSpot(float X, float Y, float Radius, float Dx, float Dy, bool Copy = false)
{
    public const float MinRadius = 0.001f, MaxRadius = 0.08f;
}

public sealed record HealSet(HealSpot[] Items)
{
    public const int MaxSpots = 200;
    private const float Feather = 1.18f, Solid = 0.72f, RingFrom = 1.05f, RingTo = 1.45f;

    [JsonIgnore] public bool IsEmpty => Items.Length == 0;

    public bool Equals(HealSet? other) => other != null && Items.AsSpan().SequenceEqual(other.Items);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in Items) hash.Add(item);
        return hash.ToHashCode();
    }

    public static HealSet? Normalize(HealSet? value)
    {
        if (value?.Items == null) return null;
        var clean = value.Items.Where(Valid).Take(MaxSpots).Select(s => s with
        {
            X = Math.Clamp(s.X, 0f, 1f), Y = Math.Clamp(s.Y, 0f, 1f),
            Radius = Math.Clamp(s.Radius, HealSpot.MinRadius, HealSpot.MaxRadius),
            Dx = Math.Clamp(s.Dx, -1f, 1f), Dy = Math.Clamp(s.Dy, -1f, 1f),
        }).ToArray();
        return clean.Length == 0 ? null : new HealSet(clean);
    }

    private static bool Valid(HealSpot s) =>
        float.IsFinite(s.X) && float.IsFinite(s.Y) && float.IsFinite(s.Radius) && float.IsFinite(s.Dx) && float.IsFinite(s.Dy);

    private static (float X, float Y, float R, float Dx, float Dy) InPixels(HealSpot s, int w, int h)
    {
        float r = Math.Max(2f, s.Radius * Math.Max(w, h));
        return (s.X * w, s.Y * h, r, s.Dx * w, s.Dy * h);
    }

    private static RectangleF Bounds(float cx, float cy, float r) => new(cx - r * Feather - 1, cy - r * Feather - 1, r * Feather * 2 + 2, r * Feather * 2 + 2);

    // The source rectangle that covers every spot touching it, together with the patches those spots copy from.
    public Rectangle Reach(Rectangle area, int fullW, int fullH)
    {
        var whole = new Rectangle(0, 0, fullW, fullH);
        for (int pass = 0; pass < 3; pass++)
        {
            bool grew = false;
            foreach (var s in Items)
            {
                var (x, y, r, dx, dy) = InPixels(s, fullW, fullH);
                if (!Rectangle.Intersect(whole, Outer(Bounds(x, y, r))).IntersectsWith(area)) continue;
                var target = Rectangle.Intersect(whole, Outer(Bounds(x, y, r * RingTo / Feather)));
                var donor = Rectangle.Intersect(whole, Outer(Bounds(x + dx, y + dy, r * RingTo / Feather)));
                var next = Rectangle.Union(Rectangle.Union(area, target), donor);
                if (next != area) { area = next; grew = true; }
            }
            if (!grew) break;
        }
        return area;
    }

    private static Rectangle Outer(RectangleF r) =>
        Rectangle.FromLTRB((int)Math.Floor(r.Left), (int)Math.Floor(r.Top), (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom));

    // img is the part of the source that starts at (originX, originY); fullW and fullH are the size of the whole source.
    public void Apply(Image<Rgb24> img, int originX, int originY, int fullW, int fullH)
    {
        foreach (var spot in Items)
        {
            var (x, y, r, dx, dy) = InPixels(spot, fullW, fullH);
            Heal(img, x - originX, y - originY, r, dx, dy, spot.Copy);
        }
    }

    private static void Heal(Image<Rgb24> img, float cx, float cy, float r, float dx, float dy, bool clone)
    {
        float outer = r * Feather;
        int x0 = Math.Max(0, (int)Math.Floor(cx - outer)), x1 = Math.Min(img.Width - 1, (int)Math.Ceiling(cx + outer));
        int y0 = Math.Max(0, (int)Math.Floor(cy - outer)), y1 = Math.Min(img.Height - 1, (int)Math.Ceiling(cy + outer));
        if (x0 > x1 || y0 > y1) return;
        float sx = cx + dx, sy = cy + dy;
        if (sx - outer < 0 || sy - outer < 0 || sx + outer > img.Width - 1 || sy + outer > img.Height - 1) return;

        var (offset, slopeX, slopeY) = clone ? (Vector3.Zero, Vector3.Zero, Vector3.Zero) : RingDifference(img, cx, cy, sx, sy, r);

        int w = x1 - x0 + 1, h = y1 - y0 + 1;
        var patch = new Vector3[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                patch[y * w + x] = Sample(img, x0 + x + dx, y0 + y + dy);

        for (int y = y0; y <= y1; y++)
        {
            var row = Row(img, y);
            for (int x = x0; x <= x1; x++)
            {
                float d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / r;
                float weight = 1f - ToneMath.Smooth(Solid, Feather, d);
                if (weight <= 0f) continue;
                var from = new Vector3(row[x].R, row[x].G, row[x].B);
                var to = patch[(y - y0) * w + (x - x0)] + offset + slopeX * (x - cx) + slopeY * (y - cy);
                var mixed = from + (to - from) * weight;
                row[x] = new Rgb24(ToByte(mixed.X), ToByte(mixed.Y), ToByte(mixed.Z));
            }
        }
    }

    private static Span<Rgb24> Row(Image<Rgb24> img, int y) => img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v), 0, 255);

    private static Vector3 Sample(Image<Rgb24> img, float x, float y)
    {
        int ix = Math.Clamp((int)MathF.Floor(x), 0, img.Width - 2), iy = Math.Clamp((int)MathF.Floor(y), 0, img.Height - 2);
        float fx = Math.Clamp(x - ix, 0f, 1f), fy = Math.Clamp(y - iy, 0f, 1f);
        var a = Pixel(img, ix, iy); var b = Pixel(img, ix + 1, iy); var c = Pixel(img, ix, iy + 1); var d = Pixel(img, ix + 1, iy + 1);
        return Vector3.Lerp(Vector3.Lerp(a, b, fx), Vector3.Lerp(c, d, fx), fy);
    }

    private static Vector3 Pixel(Image<Rgb24> img, int x, int y)
    {
        var p = Row(img, y)[x];
        return new Vector3(p.R, p.G, p.B);
    }

    // A plane fitted to the colour difference around the spot, so a patch from a gradient matches on every side.
    private static (Vector3 Mean, Vector3 SlopeX, Vector3 SlopeY) RingDifference(Image<Rgb24> img, float cx, float cy, float sx, float sy, float r)
    {
        Vector3 sum = Vector3.Zero, sumX = Vector3.Zero, sumY = Vector3.Zero;
        float xx = 0f, yy = 0f, xy = 0f, mx = 0f, my = 0f;
        int n = 0;
        foreach (float ring in new[] { RingFrom, (RingFrom + RingTo) / 2f, RingTo })
            for (int k = 0; k < 16; k++)
            {
                double a = k * Math.PI / 8;
                float ox = (float)Math.Cos(a) * r * ring, oy = (float)Math.Sin(a) * r * ring;
                if (!Inside(img, cx + ox, cy + oy) || !Inside(img, sx + ox, sy + oy)) continue;
                var d = Sample(img, cx + ox, cy + oy) - Sample(img, sx + ox, sy + oy);
                sum += d; sumX += d * ox; sumY += d * oy;
                xx += ox * ox; yy += oy * oy; xy += ox * oy; mx += ox; my += oy;
                n++;
            }
        if (n == 0) return (Vector3.Zero, Vector3.Zero, Vector3.Zero);
        var mean = sum / n;
        float cxx = xx - mx * mx / n, cyy = yy - my * my / n, cxy = xy - mx * my / n, det = cxx * cyy - cxy * cxy;
        if (n < 12 || det < 1e-3f * cxx * cyy) return (mean, Vector3.Zero, Vector3.Zero);
        var bx = sumX - sum * (mx / n);
        var by = sumY - sum * (my / n);
        var gx = (bx * cyy - by * cxy) / det;
        var gy = (by * cxx - bx * cxy) / det;
        return (mean - gx * (mx / n) - gy * (my / n), gx, gy);
    }

    private static bool Inside(Image<Rgb24> img, float x, float y) => x >= 0 && y >= 0 && x <= img.Width - 2 && y <= img.Height - 2;

    private static Vector3 RingMean(Image<Rgb24> img, float cx, float cy, float r)
    {
        var sum = Vector3.Zero;
        int n = 0;
        foreach (float ring in new[] { RingFrom, (RingFrom + RingTo) / 2f, RingTo })
            for (int k = 0; k < 16; k++)
            {
                double a = k * Math.PI / 8;
                float x = cx + (float)Math.Cos(a) * r * ring, y = cy + (float)Math.Sin(a) * r * ring;
                if (x < 0 || y < 0 || x > img.Width - 2 || y > img.Height - 2) continue;
                sum += Sample(img, x, y);
                n++;
            }
        return n == 0 ? Vector3.Zero : sum / n;
    }

    // Looks around the spot for the plainest patch of the same colour and returns where it is, in pixels of img.
    public static (float Dx, float Dy) FindDonor(Image<Rgb24> img, float cx, float cy, float r)
    {
        float margin = r * Feather + 2;
        var ours = RingMean(img, cx, cy, r);
        (float Dx, float Dy)? best = null;
        float bestScore = float.MaxValue;
        foreach (float distance in new[] { 2.6f, 3.6f, 5f })
            for (int k = 0; k < 16; k++)
            {
                double a = k * Math.PI / 8;
                float sx = cx + (float)Math.Cos(a) * r * distance, sy = cy + (float)Math.Sin(a) * r * distance;
                if (sx < margin || sy < margin || sx > img.Width - 1 - margin || sy > img.Height - 1 - margin) continue;
                float score = (RingMean(img, sx, sy, r) - ours).Length() / 255f * 2f + Texture(img, sx, sy, r) + distance * 0.01f;
                if (score < bestScore) { bestScore = score; best = (sx - cx, sy - cy); }
            }
        return best ?? (Math.Clamp(r * 2.6f, 0, Math.Max(0, img.Width - 1 - cx)), 0f);
    }

    private static float Texture(Image<Rgb24> img, float cx, float cy, float r)
    {
        var samples = new List<float> { Luma(Sample(img, cx, cy)) };
        for (int ring = 1; ring <= 2; ring++)
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4;
                samples.Add(Luma(Sample(img, cx + (float)Math.Cos(a) * r * 0.3f * ring, cy + (float)Math.Sin(a) * r * 0.3f * ring)));
            }
        float mean = samples.Average();
        return samples.Average(s => MathF.Abs(s - mean)) / 255f;
    }

    private static float Luma(Vector3 c) => 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;
}
