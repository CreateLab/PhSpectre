using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Xunit;

namespace PhSpecre.Tests;

public class GeometryMapTests
{
    private static readonly (int W, int H)[] Sizes = [(320, 200), (201, 333), (257, 257), (640, 427)];

    private static IEnumerable<PhotoAdjust> Adjustments()
    {
        foreach (int quarter in new[] { 0, 1, 2, 3 })
        foreach (float angle in new[] { 0f, 0.3f, -4.5f, 7f, 15f })
        foreach (var (aspect, zoom, panX, panY) in new (double?, float, float, float)[]
                 {
                     (null, 1f, 0f, 0f), (1.0, 1f, 0.2f, 0f), (16.0 / 9, 1.4f, -0.15f, 0.1f), (null, 2.5f, 0.6f, -0.7f),
                     (4.0 / 5, 1f, 0f, 0f)
                 })
            yield return new PhotoAdjust { Quarter = quarter, Straighten = angle, Aspect = aspect, Zoom = zoom, PanX = panX, PanY = panY };
    }

    private static Image<Rgb24> Noise(int w, int h)
    {
        var random = new Random(7);
        var image = new Image<Rgb24>(w, h);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            image[x, y] = new Rgb24((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
        return image;
    }

    private static Image<Rgb24> Ramp(int w, int h)
    {
        var image = new Image<Rgb24>(w, h);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            image[x, y] = new Rgb24((byte)Math.Round((x + 0.5) / w * 255), (byte)Math.Round((y + 0.5) / h * 255), 0);
        return image;
    }

    [Fact]
    public void Render_MatchesTheOriginalGeometryBitForBit()
    {
        foreach (var (w, h) in Sizes)
        {
            using var photo = Noise(w, h);
            foreach (var adjust in Adjustments())
            {
                if (!adjust.HasGeometry) continue;
                using var expected = Reference(photo, adjust.Normalized());
                using var actual = adjust.Render(photo);
                Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
                for (int y = 0; y < actual.Height; y++)
                    Assert.True(expected.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span
                        .SequenceEqual(actual.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span), $"{w}x{h} {adjust} differs in row {y}");
            }
        }
    }

    [Fact]
    public void Map_PointsAtTheSourcePixelThatWasRendered()
    {
        foreach (var (w, h) in Sizes)
        {
            using var photo = Ramp(w, h);
            foreach (var adjust in Adjustments())
            {
                using var rendered = adjust.Render(photo);
                var map = GeometryMap.For(adjust, w, h);
                Assert.Equal((rendered.Width, rendered.Height), (map.Width, map.Height));
                double worst = 0;
                for (int y = 2; y < rendered.Height - 2; y += 7)
                for (int x = 2; x < rendered.Width - 2; x += 7)
                {
                    var (u, v) = map.ToSource(x + 0.5, y + 0.5);
                    double dx = Math.Abs(u * w - rendered[x, y].R / 255.0 * w), dy = Math.Abs(v * h - rendered[x, y].G / 255.0 * h);
                    worst = Math.Max(worst, Math.Max(dx - 0.5 * w / 255.0, dy - 0.5 * h / 255.0));
                }
                Assert.True(worst <= 1.0, $"{w}x{h} {adjust} is off by {worst:0.00} px");
            }
        }
    }

    [Fact]
    public void Map_RoundTripsAndShiftsWithAPart()
    {
        foreach (var adjust in Adjustments())
        {
            var map = GeometryMap.For(adjust, 600, 400);
            var (u, v) = map.ToSource(31.5, 47.25);
            var (x, y) = map.ToOutput(u, v);
            Assert.Equal(31.5, x, 6);
            Assert.Equal(47.25, y, 6);
            var part = map.Part(new Rectangle(10, 20, 50, 40));
            var (pu, pv) = part.ToSource(21.5, 27.25);
            Assert.Equal(u, pu, 9);
            Assert.Equal(v, pv, 9);
            Assert.Equal((50, 40), (part.Width, part.Height));
        }
    }

    [Fact]
    public void Map_WithoutGeometryIsTheIdentity()
    {
        var map = GeometryMap.For(new PhotoAdjust { Exposure = 1 }, 301, 199);
        Assert.Equal((301, 199), (map.Width, map.Height));
        Assert.Equal((0.5, 0.5), map.ToSource(150.5, 99.5));
    }

    private static Image<Rgb24> Reference(Image<Rgb24> photo, PhotoAdjust a)
    {
        var img = photo.Clone();
        if (a.Quarter != 0)
            img.Mutate(x => x.Rotate(a.Quarter switch { 1 => RotateMode.Rotate90, 2 => RotateMode.Rotate180, _ => RotateMode.Rotate270 }));
        var (cw, ch) = ReferenceCrop(img.Width, img.Height, a);
        var (dx, dy) = ReferenceFit(img.Width, img.Height, cw, ch, a.Straighten, a.PanX * cw, a.PanY * ch);
        if (a.Straighten != 0f)
        {
            double t = a.Straighten * Math.PI / 180.0, cos = Math.Cos(t), sin = Math.Sin(t);
            double sx = img.Width / 2.0 + dx * cos + dy * sin, sy = img.Height / 2.0 - dx * sin + dy * cos;
            double bw = cw * Math.Abs(cos) + ch * Math.Abs(sin), bh = cw * Math.Abs(sin) + ch * Math.Abs(cos);
            int hw = (int)Math.Ceiling(bw / 2) + 4, hh = (int)Math.Ceiling(bh / 2) + 4;
            int px = (int)Math.Round(sx), py = (int)Math.Round(sy);
            var region = new Rectangle(px - hw, py - hh, hw * 2, hh * 2);
            if (region.X >= 0 && region.Y >= 0 && region.Right <= img.Width && region.Bottom <= img.Height
                && (region.Width < img.Width || region.Height < img.Height))
            {
                img.Mutate(x => x.Crop(region).Rotate(a.Straighten));
                double ox = (sx - px) * cos - (sy - py) * sin, oy = (sx - px) * sin + (sy - py) * cos;
                int rx = Math.Clamp((int)Math.Round((img.Width - cw) / 2.0 + ox), 0, Math.Max(0, img.Width - cw));
                int ry = Math.Clamp((int)Math.Round((img.Height - ch) / 2.0 + oy), 0, Math.Max(0, img.Height - ch));
                img.Mutate(x => x.Crop(new Rectangle(rx, ry, Math.Min(cw, img.Width - rx), Math.Min(ch, img.Height - ry))));
                return img;
            }
            img.Mutate(x => x.Rotate(a.Straighten));
        }
        int cx = Math.Clamp((int)Math.Round((img.Width - cw) / 2.0 + dx), 0, Math.Max(0, img.Width - cw));
        int cy = Math.Clamp((int)Math.Round((img.Height - ch) / 2.0 + dy), 0, Math.Max(0, img.Height - ch));
        var rect = new Rectangle(cx, cy, Math.Min(cw, img.Width - cx), Math.Min(ch, img.Height - cy));
        if (rect.Width != img.Width || rect.Height != img.Height) img.Mutate(x => x.Crop(rect));
        return img;
    }

    private static (int, int) ReferenceCrop(int w, int h, PhotoAdjust a)
    {
        double r = a.Aspect ?? (double)w / h;
        double t = Math.Abs(a.Straighten) * Math.PI / 180.0;
        double cos = Math.Cos(t), sin = Math.Sin(t);
        double ch = Math.Min(h / (r * sin + cos), w / (r * cos + sin));
        ch /= a.Zoom;
        int outH = Math.Max(1, (int)Math.Floor(ch));
        int outW = Math.Max(1, (int)Math.Floor(ch * r));
        return (Math.Min(outW, w), Math.Min(outH, h));
    }

    private static (double, double) ReferenceFit(int w, int h, int cw, int ch, float degrees, double dx, double dy)
    {
        if (dx == 0 && dy == 0) return (0, 0);
        double t = degrees * Math.PI / 180.0, cos = Math.Cos(t), sin = Math.Sin(t);
        bool Fits(double k)
        {
            double x = dx * k, y = dy * k;
            double ex = Math.Abs(x * cos + y * sin) + cw / 2.0 * Math.Abs(cos) + ch / 2.0 * Math.Abs(sin);
            double ey = Math.Abs(-x * sin + y * cos) + cw / 2.0 * Math.Abs(sin) + ch / 2.0 * Math.Abs(cos);
            return ex <= w / 2.0 - 1 && ey <= h / 2.0 - 1;
        }
        if (Fits(1)) return (dx, dy);
        double lo = 0, hi = 1;
        for (int i = 0; i < 24; i++) { double mid = (lo + hi) / 2; if (Fits(mid)) lo = mid; else hi = mid; }
        return (dx * lo, dy * lo);
    }
}
