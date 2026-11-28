using PhSpectre.ColorGrading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

// The order a photo is developed in: cleaning (the sliders', then the preset's), geometry and tone, the Look.
public static class PhotoPipeline
{
    // Takes over `photo`: the result may be the same image, and otherwise the photo is disposed. Working in place
    // keeps one full-size copy in memory instead of three.
    public static Image<Rgb24> Develop(Image<Rgb24> photo, PhotoAdjust? adjust, GradeStack? look, SkinMask? skin = null)
    {
        ArgumentNullException.ThrowIfNull(photo);
        var img = photo;
        try
        {
            var settings = (adjust ?? new PhotoAdjust()).Normalized();
            // One mask of the whole photo serves both kinds of smoothing and the background.
            if (skin == null && (settings.NeedsMask || look is { SmoothsSkin: true }))
                skin = SkinRetouch.Segmenter?.Segment(img);
            Action<Image<Rgb24>>? lookCleaning = look is { Cleans: true } ? i => look.Clean(i, skin: skin) : null;
            if (!settings.IsNoOp || lookCleaning != null) img = settings.RenderOwned(img, skin, lookCleaning);
            look?.Apply(img, clean: false);
            return img;
        }
        catch
        {
            img.Dispose();
            throw;
        }
    }
}
