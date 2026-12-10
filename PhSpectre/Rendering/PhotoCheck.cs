using PhSpectre.Masking;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

public sealed record SkinTone(double Brightness, double Hue, double Saturation, string Verdict);

public sealed record PhotoCheckResult(
    double MedianBrightness, double HighlightClipping, double NearWhite, double ShadowClipping, SkinTone? Skin, IReadOnlyList<string> Problems);

public static class PhotoCheck
{
    private const int NearWhiteLevel = 245;
    private const float SkinThreshold = 0.6f;
    private const double MinSkinShare = 0.003;

    public static PhotoCheckResult Run(Image<Rgb24> image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var histogram = ImageHistogram.Compute(image);
        double median = histogram.Percentile(0.5);
        double nearWhite = (double)Enumerable.Range(NearWhiteLevel, 256 - NearWhiteLevel).Sum(i => (long)histogram.Luma[i]) / Math.Max(1, histogram.Total);
        var skin = Skin(image);

        var problems = new List<string>();
        if (histogram.HighlightClipping > 0.01 || nearWhite > 0.03)
            problems.Add("Highlights are blown or close to it: lower highlights, then whites or exposure.");
        if (histogram.ShadowClipping > 0.05) problems.Add("A lot of pure black: lift shadows or blacks.");
        if (median < 0.28) problems.Add("Dark overall.");
        if (skin != null && skin.Verdict != "ok") problems.Add($"Skin: {skin.Verdict}.");
        return new PhotoCheckResult(median, histogram.HighlightClipping, nearWhite, histogram.ShadowClipping, skin, problems);
    }

    private static SkinTone? Skin(Image<Rgb24> image)
    {
        if (SkinRetouch.Segmenter?.Segment(image)?.Classes is not { } classes) return null;
        var face = classes[PersonClass.FaceSkin];
        double r = 0, g = 0, b = 0;
        long count = 0;
        image.ProcessPixelRows(rows =>
        {
            for (int y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                int my = y * classes.Height / rows.Height;
                for (int x = 0; x < row.Length; x++)
                {
                    if (face[my * classes.Width + x * classes.Width / row.Length] < SkinThreshold) continue;
                    r += row[x].R; g += row[x].G; b += row[x].B; count++;
                }
            }
        });
        return count < image.Width * image.Height * MinSkinShare ? null : Judge(r / count, g / count, b / count);
    }

    public static SkinTone Judge(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min;
        double hue = delta <= 0 ? 0 : max == r ? 60 * ((g - b) / delta) : max == g ? 60 * ((b - r) / delta) + 120 : 60 * ((r - g) / delta) + 240;
        if (hue > 180) hue -= 360;
        double saturation = max <= 0 ? 0 : delta / max;
        double brightness = (0.299 * r + 0.587 * g + 0.114 * b) / 255;
        string verdict = saturation < 0.15 ? "grey, lacks colour: a little warmer or more vibrance"
            : hue < 13 ? "pink/magenta: lower tint (towards green) or raise hue_red and hue_orange"
            : hue > 32 ? "yellow/green: raise tint or lower temperature"
            : saturation > 0.55 ? "too saturated/orange: lower saturation_orange"
            : brightness < 0.38 ? "faces are dark: raise exposure on a skin or person mask"
            : brightness > 0.82 ? "faces are too bright: lower highlights or exposure"
            : "ok";
        return new SkinTone(brightness, hue, saturation, verdict);
    }
}
