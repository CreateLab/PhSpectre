using PhSpectre.Masking;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Rendering;

public sealed record QualityScore(int Total, int Sharpness, int Exposure, int? Noise, int? Tilt, int? Iso, bool HasFaces);

public static class PhotoQuality
{
    private const int WorkSide = 512;
    private const int Tile = 8;
    private const double SharpFloor = 2.0;
    private const double SharpCeiling = 40.0;
    private const double TargetMedian = 0.46;
    private const double FaceShare = 0.012;
    private const double MinSubjectShare = 0.003;
    private const int MinSubjectTiles = 3;
    private const double WeightSharpness = 0.45;
    private const double WeightExposure = 0.30;
    private const double WeightNoise = 0.15;
    private const double WeightTilt = 0.10;

    public static QualityScore Score(Image<Rgb24> image, int? iso = null)
    {
        ArgumentNullException.ThrowIfNull(image);

        var face = FaceRegion(image);
        var region = face ?? SubjectRegion(image);

        double sharpness = Sharpness(image, region);
        double exposure = Exposure(image, region?.Box);
        double? noise = iso is > 0 ? Math.Clamp(1 - Math.Log2(iso.Value / 800.0) / 4, 0, 1) : null;
        double? tilt = Tilt(image);

        double total = sharpness * WeightSharpness + exposure * WeightExposure;
        double weight = WeightSharpness + WeightExposure;
        if (noise is { } n) { total += n * WeightNoise; weight += WeightNoise; }
        if (tilt is { } t) { total += t * WeightTilt; weight += WeightTilt; }

        return new QualityScore(Percent(total / weight), Percent(sharpness), Percent(exposure),
            noise is { } nv ? Percent(nv) : null, tilt is { } tv ? Percent(tv) : null, iso is > 0 ? iso : null, face != null);
    }

    public static (RectangleF? Face, RectangleF? Subject) Locate(Image<Rgb24> image)
    {
        var classes = SkinRetouch.Segmenter?.Segment(image)?.Classes;
        var face = classes == null ? null : Find(classes[PersonClass.FaceSkin], classes.Width, classes.Height, FaceShare, 0f);
        var map = SubjectSegmentation.Current?.Segment(image);
        var subject = map == null ? null : Find(map.Values, map.Width, map.Height, MinSubjectShare, 0f);
        return (face?.Box, subject?.Box);
    }

    private static int Percent(double value) => (int)Math.Round(Math.Clamp(value, 0, 1) * 100);

    private sealed record Region(RectangleF Box, float[] Values, int Width, int Height);

    private static Region? FaceRegion(Image<Rgb24> image)
    {
        var classes = SkinRetouch.Segmenter?.Segment(image)?.Classes;
        return classes == null ? null : Find(classes[PersonClass.FaceSkin], classes.Width, classes.Height, FaceShare, 0.2f);
    }

    private static Region? SubjectRegion(Image<Rgb24> image)
    {
        var map = SubjectSegmentation.Current?.Segment(image);
        return map == null ? null : Find(map.Values, map.Width, map.Height, MinSubjectShare, 0.05f);
    }

    private static Region? Find(float[] values, int width, int height, double minShare, float margin)
    {
        int count = 0, left = width, top = height, right = -1, bottom = -1;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            if (values[y * width + x] < 0.5f) continue;
            count++;
            if (x < left) left = x;
            if (x > right) right = x;
            if (y < top) top = y;
            if (y > bottom) bottom = y;
        }
        if (count == 0 || (double)count / (width * height) < minShare) return null;
        float x0 = Math.Max(0, (float)left / width - margin), y0 = Math.Max(0, (float)top / height - margin);
        float x1 = Math.Min(1, (float)(right + 1) / width + margin), y1 = Math.Min(1, (float)(bottom + 1) / height + margin);
        return new Region(new RectangleF(x0, y0, x1 - x0, y1 - y0), values, width, height);
    }

    private static double Sharpness(Image<Rgb24> image, Region? region)
    {
        var (width, height, luma) = Luminance(image);
        if (width < 3 * Tile || height < 3 * Tile) return 0;

        var inside = new List<double>();
        var all = new List<double>();
        for (int ty = 0; ty + Tile <= height; ty += Tile)
        for (int tx = 0; tx + Tile <= width; tx += Tile)
        {
            double value = TileEnergy(luma, width, height, tx, ty);
            all.Add(value);
            if (region != null && Covered(region, (tx + Tile / 2f) / width, (ty + Tile / 2f) / height)) inside.Add(value);
        }

        var tiles = inside.Count >= MinSubjectTiles ? inside : all;
        tiles.Sort();
        double top = tiles[Math.Min(tiles.Count - 1, (int)(tiles.Count * 0.9))];
        return Math.Clamp(Math.Log(Math.Max(top, 1e-6) / SharpFloor) / Math.Log(SharpCeiling / SharpFloor), 0, 1);
    }

    private static bool Covered(Region region, float x, float y)
    {
        int mx = Math.Clamp((int)(x * region.Width), 0, region.Width - 1), my = Math.Clamp((int)(y * region.Height), 0, region.Height - 1);
        return region.Values[my * region.Width + mx] >= 0.5f;
    }

    private static double TileEnergy(float[] luma, int width, int height, int left, int top)
    {
        double sum = 0;
        int count = 0;
        for (int y = Math.Max(top, 1); y < Math.Min(top + Tile, height - 1); y++)
        for (int x = Math.Max(left, 1); x < Math.Min(left + Tile, width - 1); x++)
        {
            int i = y * width + x;
            sum += Math.Abs(4 * luma[i] - luma[i - 1] - luma[i + 1] - luma[i - width] - luma[i + width]);
            count++;
        }
        return count == 0 ? 0 : sum / count;
    }

    private static double Exposure(Image<Rgb24> image, RectangleF? focusBox)
    {
        byte[]? mask = null;
        if (focusBox is { } f)
        {
            mask = new byte[image.Width * image.Height];
            int x0 = (int)(f.Left * image.Width), x1 = Math.Min(image.Width, (int)Math.Ceiling(f.Right * image.Width));
            int y0 = (int)(f.Top * image.Height), y1 = Math.Min(image.Height, (int)Math.Ceiling(f.Bottom * image.Height));
            for (int y = y0; y < y1; y++) Array.Fill(mask, (byte)255, y * image.Width + x0, x1 - x0);
        }

        var whole = ImageHistogram.Compute(image);
        var focus = mask == null ? whole : ImageHistogram.Compute(image, null, mask);
        if (focus.Total == 0) focus = whole;

        double median = focus.Percentile(0.5);
        double medianPenalty = Math.Clamp(Math.Abs(median - TargetMedian) / 0.3, 0, 1);
        double clipPenalty = Math.Clamp((whole.HighlightClipping + whole.ShadowClipping * 0.5 - 0.08) / 0.4, 0, 1);
        double rangePenalty = Math.Clamp((0.5 - (whole.Percentile(0.99) - whole.Percentile(0.01))) / 0.3, 0, 1);
        return 1 - 0.45 * medianPenalty - 0.25 * clipPenalty - 0.15 * rangePenalty;
    }

    private static double? Tilt(Image<Rgb24> image)
    {
        if (HorizonDetector.Detect(image, 10f) is not { } degrees) return null;
        return 1 - Math.Clamp((Math.Abs(degrees) - 0.5) / 5, 0, 1);
    }

    private static (int Width, int Height, float[] Luma) Luminance(Image<Rgb24> source)
    {
        int longSide = Math.Max(source.Width, source.Height);
        using var small = longSide > WorkSide
            ? source.Clone(x => x.Resize(new ResizeOptions
            {
                Mode = ResizeMode.Max,
                Size = new Size(WorkSide, WorkSide),
                Sampler = KnownResamplers.Box
            }))
            : source.Clone();
        var luma = new float[small.Width * small.Height];
        int width = small.Width;
        small.ProcessPixelRows(rows =>
        {
            for (int y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++) luma[y * width + x] = 0.299f * row[x].R + 0.587f * row[x].G + 0.114f * row[x].B;
            }
        });
        return (small.Width, small.Height, luma);
    }
}
