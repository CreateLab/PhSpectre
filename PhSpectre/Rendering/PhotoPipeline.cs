using PhSpectre.ColorGrading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

public static class PhotoPipeline
{
    public static Image<Rgb24> Develop(Image<Rgb24> photo, PhotoAdjust? adjust, GradeStack? look, SkinMask? skin = null)
    {
        ArgumentNullException.ThrowIfNull(photo);
        var img = photo;
        try
        {
            var settings = (adjust ?? new PhotoAdjust()).Normalized();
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
