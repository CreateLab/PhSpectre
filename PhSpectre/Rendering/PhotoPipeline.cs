using PhSpectre.ColorGrading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

public static class PhotoPipeline
{
    public static Image<Rgb24> Develop(Image<Rgb24> photo, PhotoAdjust? adjust, GradeStack? look, SkinMask? skin = null,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(photo);
        var img = photo;
        try
        {
            var settings = (adjust ?? new PhotoAdjust()).Normalized();
            NoiseReduction.NoiseProfile? noise = null;
            float ai = Math.Max(settings.AiDenoise, look?.AiDenoise ?? 0f);
            if (ai > 0f && AiDenoiser.Current is { } denoiser)
            {
                if (denoiser.Check())
                {
                    if (settings.HasNoiseReduction || look is { Cleans: true }) noise = NoiseReduction.Measure(img);
                    denoiser.Apply(img, ai, progress, ct);
                }
                else if (denoiser.Broken) throw new AiDenoiseException("The AI denoiser stopped working.");
            }
            ct.ThrowIfCancellationRequested();
            if (skin == null && (settings.NeedsMask || look is { SmoothsSkin: true }))
                skin = SkinRetouch.Segmenter?.Segment(img);
            Action<Image<Rgb24>>? lookCleaning = look is { Cleans: true } ? i => look.Clean(i, noise, skin) : null;
            if (!settings.IsNoOp || lookCleaning != null) img = settings.RenderOwned(img, skin, lookCleaning, noise);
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
