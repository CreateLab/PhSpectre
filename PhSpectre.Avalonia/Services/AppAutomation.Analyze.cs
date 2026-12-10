using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Avalonia.Services;

public sealed record AutomationAnalysis(
    string Photo, int Width, int Height, IReadOnlyDictionary<string, string> Exif,
    double MedianBrightness, double ShadowClippingPercent, double HighlightClippingPercent, double TonalRange,
    string ColorCast, int Sharpness, AutomationNoise Noise, double? SuggestedStraighten,
    IReadOnlyDictionary<string, double>? FaceBox, IReadOnlyDictionary<string, double>? SubjectBox,
    IReadOnlyDictionary<string, double> SuggestedValues, IReadOnlyList<string> Issues, IReadOnlyList<string> RecommendedGuides);

public sealed partial class AppAutomation
{
    public async Task<AutomationAnalysis> Analyze()
    {
        var noise = await MeasureNoise();
        var (path, name) = await OnUi(() => { RequirePhoto(); return (Process.LoadedPath!, Process.PhotoName); });
        return await Task.Run(() =>
        {
            using var photo = FastDecode.LoadUpright(path);
            return AnalysisOf(photo, path, name, noise);
        });
    }

    private static AutomationAnalysis AnalysisOf(Image<Rgb24> photo, string path, string name, AutomationNoise noise)
    {
        var result = PhotoAnalysis.Analyze(photo, noise.Iso);
        var suggested = new Dictionary<string, double>();
        foreach (var knob in Knobs)
            if (knob.Get(result.Suggested) is var v && v != knob.Get(new PhotoAdjust()))
                suggested[knob.Name] = Math.Round((double)v, 2);
        return new AutomationAnalysis(name, photo.Width, photo.Height, ExifOf(path),
            Math.Round(result.MedianBrightness * 100, 1), Math.Round(result.ShadowClipping * 100, 2),
            Math.Round(result.HighlightClipping * 100, 2), Math.Round(result.Range * 100, 1),
            result.ColorCast, result.Sharpness, noise,
            result.Straighten is { } s ? Math.Round((double)s, 2) : null,
            BoxValues(result.Face), BoxValues(result.Subject), suggested, result.Issues, result.Guides);
    }

    private static IReadOnlyDictionary<string, double>? BoxValues(RectangleF? box) => box is { } b
        ? new Dictionary<string, double>
        {
            ["left"] = Math.Round(b.Left, 3), ["top"] = Math.Round(b.Top, 3),
            ["right"] = Math.Round(b.Right, 3), ["bottom"] = Math.Round(b.Bottom, 3),
        }
        : null;

    private static IReadOnlyDictionary<string, string> ExifOf(string path)
    {
        var found = new Dictionary<string, string>();
        if (PaletteImageRenderer.ReadMetadata(path) is not { } m) return found;
        foreach (var (key, value) in new[]
        {
            ("camera", m.Camera), ("lens", m.Lens), ("focal_length", m.Focal), ("aperture", m.Aperture), ("shutter", m.Shutter),
            ("iso", m.Iso), ("exposure_bias", m.ExposureBias), ("date", m.Date), ("film_simulation", m.FilmSimulation),
        })
            if (!string.IsNullOrWhiteSpace(value)) found[key] = value;
        return found;
    }
}
