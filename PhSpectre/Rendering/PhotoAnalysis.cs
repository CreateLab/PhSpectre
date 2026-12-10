using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Rendering;

public sealed record PhotoAnalysisResult(
    double MedianBrightness, double ShadowClipping, double HighlightClipping, double Range,
    string ColorCast, float? Straighten, int Sharpness, RectangleF? Face, RectangleF? Subject,
    PhotoAdjust Suggested, IReadOnlyList<string> Issues, IReadOnlyList<string> Guides);

public static class PhotoAnalysis
{
    private const int WorkSide = 1024;
    private const float TiltWorthFixing = 0.5f;
    private const int SoftSharpness = 35;
    private const double SmallSubject = 0.12;
    private const double ThirdTolerance = 0.07;

    public static PhotoAnalysisResult Analyze(Image<Rgb24> photo, int? iso = null)
    {
        ArgumentNullException.ThrowIfNull(photo);
        int longSide = Math.Max(photo.Width, photo.Height);
        double k = Math.Min(1.0, (double)WorkSide / longSide);
        using var image = photo.Clone(x => x.Resize(Math.Max(1, (int)(photo.Width * k)), Math.Max(1, (int)(photo.Height * k))));

        var histogram = ImageHistogram.Compute(image);
        double median = histogram.Percentile(0.5);
        double range = histogram.Percentile(0.99) - histogram.Percentile(0.01);
        var cast = ColorCast(image);
        float? tilt = HorizonDetector.Detect(image, 10f) is { } t && Math.Abs(t) >= TiltWorthFixing ? t : null;
        var sharpness = PhotoQuality.Score(image, iso).Sharpness;
        var (face, subject) = PhotoQuality.Locate(image);

        var issues = new List<string>();
        if (tilt is { } angle) issues.Add(FormattableString.Invariant($"Looks tilted: straighten {angle:0.0} would level it (check that the tilt is not intentional)."));
        if (median < 0.25) issues.Add("Dark overall: raise exposure or shadows, unless it is a night or low-key shot.");
        if (median > 0.72) issues.Add("Very bright overall: lower exposure or highlights, unless it is a high-key shot.");
        if (histogram.HighlightClipping > 0.03) issues.Add(FormattableString.Invariant($"{histogram.HighlightClipping * 100:0.#}% of highlights are clipped: lower highlights or whites."));
        if (histogram.ShadowClipping > 0.05) issues.Add(FormattableString.Invariant($"{histogram.ShadowClipping * 100:0.#}% is pure black: lift shadows or blacks if there should be detail."));
        if (range < 0.55) issues.Add("Flat contrast: add contrast, or raise whites and lower blacks.");
        if (cast != "neutral" && cast != "unknown") issues.Add($"Colour cast: {cast}. Fix with temperature/tint if the light was not meant to look like that.");
        if (sharpness < SoftSharpness) issues.Add("The picture looks soft or blurred: check at 100% with get_detail_preview; blur cannot be repaired.");
        if (face is { } f) issues.Add("A face was found: check that the eyes are open and sharp.");
        if (face == null && subject is { } s)
        {
            if (s.Width * s.Height < SmallSubject) issues.Add("The subject is small in the frame: consider add_mask subject and frame_mask.");
            else if (!NearThirdOrCentre(s)) issues.Add("The subject is neither centred nor on a third line: consider moving the crop.");
        }

        var guides = new List<string> { "basics" };
        if (face != null) guides.Add("portrait");
        else if (subject is { } small && small.Width * small.Height < 0.35) guides.Add("wildlife");
        else guides.Add("landscape");
        if (iso >= 1600 || median < 0.2) guides.Add("night");

        return new PhotoAnalysisResult(median, histogram.ShadowClipping, histogram.HighlightClipping, range, cast, tilt, sharpness,
            face, subject, AutoTone.Suggest(histogram), issues, guides);
    }

    private static bool NearThirdOrCentre(RectangleF box)
    {
        double x = box.X + box.Width / 2;
        return new[] { 1.0 / 3, 0.5, 2.0 / 3 }.Any(line => Math.Abs(x - line) <= ThirdTolerance);
    }

    private static string ColorCast(Image<Rgb24> image)
    {
        long r = 0, g = 0, b = 0, count = 0;
        image.ProcessPixelRows(rows =>
        {
            for (int y = 0; y < rows.Height; y++)
            foreach (var p in rows.GetRowSpan(y))
            {
                int max = Math.Max(p.R, Math.Max(p.G, p.B)), min = Math.Min(p.R, Math.Min(p.G, p.B));
                if (max - min > 60 || max < 60 || min > 230) continue;
                r += p.R; g += p.G; b += p.B; count++;
            }
        });
        if (count < image.Width * image.Height / 20) return "unknown";
        double warm = (double)(r - b) / count, green = (g - (r + b) / 2.0) / count;
        var parts = new List<string>();
        if (warm > 12) parts.Add("warm (yellow/orange)");
        if (warm < -12) parts.Add("cool (blue)");
        if (green > 8) parts.Add("green");
        if (green < -8) parts.Add("magenta");
        return parts.Count == 0 ? "neutral" : string.Join(", ", parts);
    }
}
