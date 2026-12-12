using PhSpectre.ColorGrading;
using PhSpectre.Masking;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

public static class PhotoPipeline
{
    public static Image<Rgb24> Develop(Image<Rgb24> photo, PhotoAdjust? adjust, GradeStack? look, SkinMask? skin = null,
        IProgress<double>? progress = null, CancellationToken ct = default, MaskSet? masks = null, IMaskMaps? maps = null)
    {
        ArgumentNullException.ThrowIfNull(photo);
        var img = photo;
        try
        {
            var settings = (adjust ?? new PhotoAdjust()).Normalized();
            NoiseReduction.NoiseProfile? noise = null;
            float ai = Math.Max(settings.AiDenoise, look?.AiDenoise ?? 0f);
            float denoised = 0f;
            if (ai > 0f && AiDenoiser.Current is { } denoiser)
            {
                if (denoiser.Check())
                {
                    if (settings.HasNoiseReduction || look is { Cleans: true }) noise = NoiseReduction.Measure(img).AfterAiDenoise(ai / 100f);
                    denoiser.Apply(img, ai, progress, ct);
                    denoised = ai / 100f;
                }
                else if (denoiser.Broken) throw new AiDenoiseException("The AI denoiser stopped working.");
            }
            ct.ThrowIfCancellationRequested();
            if (skin == null && (settings.NeedsMask || look is { SmoothsSkin: true }))
                skin = SkinRetouch.Segmenter?.Segment(img);
            Action<Image<Rgb24>>? lookCleaning = look is { Cleans: true } ? i => look.Clean(i, noise, skin) : null;
            var local = masks is { HasActive: true } ? new MaskSet(masks.Items.Where(m => m.IsActive).ToArray()) : null;
            GeometryMap map = default;
            if (local != null)
            {
                map = GeometryMap.For(settings, img.Width, img.Height);
                if (maps == null)
                {
                    var sources = new MaskSources(img, skin);
                    sources.Prepare(local, img, ct);
                    maps = sources;
                }
            }
            var developed = local != null ? settings.WithoutFinish() : settings;
            if (!developed.IsNoOp || lookCleaning != null) img = developed.RenderOwned(img, skin, lookCleaning, noise, denoised: denoised);
            if (local != null)
            {
                MaskRenderer.Apply(img, local, map, maps, ct: ct, denoised: denoised);
                settings.FinishInPlace(img, 0);
            }
            look?.Apply(img, clean: false, denoised: denoised);
            return img;
        }
        catch
        {
            img.Dispose();
            throw;
        }
    }
}
