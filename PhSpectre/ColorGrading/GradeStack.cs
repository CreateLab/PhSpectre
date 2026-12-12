using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.ColorGrading;

public sealed class GradeStack
{
    public LrPreset? Preset { get; set; }
    public float PresetStrength { get; set; } = 1f;
    public bool PresetEnabled { get; set; } = true;

    public CubeLut? Lut { get; set; }
    public float LutStrength { get; set; } = 1f;
    public bool LutEnabled { get; set; } = true;

    public SavedLook? Saved { get; set; }
    public float SavedStrength { get; set; } = 1f;
    public bool SavedEnabled { get; set; } = true;

    private SavedLook? ActiveSaved => Saved != null && SavedEnabled && SavedStrength > 0f ? Saved : null;

    private GradeStack Inside(SavedLook look) => new()
    {
        Preset = look.Preset, PresetStrength = look.PresetStrength, Lut = look.Lut, LutStrength = look.LutStrength,
    };

    public bool SmoothsSkin =>
        (Preset != null && PresetEnabled && PresetStrength > 0f && Preset.Get("SkinSmoothing") > 0f)
        || (ActiveSaved is { } look && (look.Adjust.HasSkinSmoothing || Inside(look).SmoothsSkin));

    public bool SavedDehazes => ActiveSaved is { } look && look.Adjust.Dehaze != 0f;

    public float AiDenoise => ActiveSaved is { } look ? look.Adjust.AiDenoise * SavedStrength : 0f;

    public bool Cleans =>
        (Preset != null && PresetEnabled && PresetStrength > 0f && LrPresetApplier.Cleans(Preset))
        || (ActiveSaved is { } look && (look.Adjust.HasCleaning || Inside(look).Cleans));

    public void Clean(Image<Rgb24> image, NoiseReduction.NoiseProfile? noise = null, SkinMask? skin = null)
    {
        if (ActiveSaved is { } look)
        {
            var a = look.Adjust;
            (a with { NoiseLuma = a.NoiseLuma * SavedStrength, NoiseColor = a.NoiseColor * SavedStrength, SkinSmoothing = a.SkinSmoothing * SavedStrength })
                .CleanInPlace(image, noise, skin);
            var inner = Inside(look);
            inner.PresetStrength *= SavedStrength;
            inner.Clean(image, noise, skin);
        }
        if (Preset != null && PresetEnabled) LrPresetApplier.Clean(image, Preset, PresetStrength, noise, skin);
    }

    public bool IsEmpty => ActiveSaved == null
        && !((Preset != null && PresetEnabled && PresetStrength > 0f) || (Lut != null && LutEnabled && LutStrength > 0f));

    public void Apply(Image<Rgb24> image, bool wholeFrameEffects = true, bool detail = true, int photoLongSide = 0,
        NoiseReduction.NoiseProfile? noise = null, SkinMask? skin = null, bool clean = true, FramePart? frame = null, float denoised = 0f)
    {
        ArgumentNullException.ThrowIfNull(image);
        bool cleaned = false;
        if (ActiveSaved is { } look)
        {
            if (clean && detail) { Clean(image, noise, skin); cleaned = true; }
            int longSide = photoLongSide > 0 ? photoLongSide : Math.Max(image.Width, image.Height);
            using var before = SavedStrength < 1f ? image.Clone() : null;
            var tone = look.Adjust.ToneOnly();
            if (!detail) tone = tone with { Sharpness = 0, Clarity = 0, Texture = 0, Dehaze = 0, Defringe = 0 };
            if (tone.HasTone) tone.ToneInPlace(image, wholeFrameEffects, longSide, frame, denoised);
            Inside(look).Apply(image, wholeFrameEffects, detail, longSide, noise, skin, clean: false, frame, denoised);
            if (before != null) Blend(before, image, SavedStrength);
        }
        if (Preset != null && PresetEnabled) LrPresetApplier.Apply(image, Preset, PresetStrength, wholeFrameEffects, detail, photoLongSide, noise, skin, clean && !cleaned, frame, denoised);
        if (Lut != null && LutEnabled) LutApplier.Apply(image, Lut, LutStrength);
    }

    private static void Blend(Image<Rgb24> original, Image<Rgb24> image, float strength)
    {
        Parallel.For(0, image.Height, y =>
        {
            var from = original.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            var row = image.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < row.Length; x++)
            {
                var a = from[x];
                var b = row[x];
                row[x] = new Rgb24(Rendering.ToneMath.Lerp(a.R, b.R, strength), Rendering.ToneMath.Lerp(a.G, b.G, strength), Rendering.ToneMath.Lerp(a.B, b.B, strength));
            }
        });
    }


    public Image<Rgb24> Render(Image<Rgb24> source, SkinMask? skin = null, bool clean = true)
    {
        var copy = source.Clone();
        Apply(copy, skin: skin, clean: clean);
        return copy;
    }
}
