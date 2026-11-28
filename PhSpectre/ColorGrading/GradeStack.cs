using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.ColorGrading;

// Preset first, then LUT, each with its own strength and switch.
public sealed class GradeStack
{
    public LrPreset? Preset { get; set; }
    public float PresetStrength { get; set; } = 1f;
    public bool PresetEnabled { get; set; } = true;

    public CubeLut? Lut { get; set; }
    public float LutStrength { get; set; } = 1f;
    public bool LutEnabled { get; set; } = true;

    // The user's own look. It carries its preset and LUT, so the two layers above are empty while it is on.
    public SavedLook? Saved { get; set; }
    public float SavedStrength { get; set; } = 1f;
    public bool SavedEnabled { get; set; } = true;

    private SavedLook? ActiveSaved => Saved != null && SavedEnabled && SavedStrength > 0f ? Saved : null;

    private GradeStack Inside(SavedLook look) => new()
    {
        Preset = look.Preset, PresetStrength = look.PresetStrength, Lut = look.Lut, LutStrength = look.LutStrength,
    };

    /// <summary>An active layer smooths skin, so a skin mask is needed.</summary>
    public bool SmoothsSkin =>
        (Preset != null && PresetEnabled && PresetStrength > 0f && Preset.Get("SkinSmoothing") > 0f)
        || (ActiveSaved is { } look && (look.Adjust.HasSkinSmoothing || Inside(look).SmoothsSkin));

    /// <summary>An active layer reduces noise or smooths skin.</summary>
    public bool Cleans =>
        (Preset != null && PresetEnabled && PresetStrength > 0f && LrPresetApplier.Cleans(Preset))
        || (ActiveSaved is { } look && (look.Adjust.HasCleaning || Inside(look).Cleans));

    // The cleaning part alone, in place. Apply(..., clean: false) does the rest.
    public void Clean(Image<Rgb24> image, NoiseReduction.NoiseProfile? noise = null, SkinMask? skin = null)
    {
        if (ActiveSaved is { } look)
        {
            // Amounts scale with the strength of the look.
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

    // For a piece of a photo pass wholeFrameEffects = false with the photo's long side, noise profile and skin
    // mask. detail = false skips noise reduction, skin smoothing and sharpening.
    public void Apply(Image<Rgb24> image, bool wholeFrameEffects = true, bool detail = true, int photoLongSide = 0,
        NoiseReduction.NoiseProfile? noise = null, SkinMask? skin = null, bool clean = true)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (ActiveSaved is { } look)
        {
            if (clean && detail) Clean(image, noise, skin);
            int longSide = photoLongSide > 0 ? photoLongSide : Math.Max(image.Width, image.Height);
            // Below full strength the result is blended with the picture it started from.
            using var before = SavedStrength < 1f ? image.Clone() : null;
            var tone = look.Adjust.ToneOnly();
            if (!detail) tone = tone with { Sharpness = 0 };
            if (tone.HasTone) tone.ToneInPlace(image, wholeFrameEffects, longSide);
            Inside(look).Apply(image, wholeFrameEffects, detail, longSide, noise, skin, clean: false);
            if (before != null) Blend(before, image, SavedStrength);
        }
        if (Preset != null && PresetEnabled) LrPresetApplier.Apply(image, Preset, PresetStrength, wholeFrameEffects, detail, photoLongSide, noise, skin, clean);
        if (Lut != null && LutEnabled) LutApplier.Apply(image, Lut, LutStrength);
    }

    // Moves `image` back towards `original`: 1 keeps the image, 0 gives the original.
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
                row[x] = new Rgb24(Mix(a.R, b.R, strength), Mix(a.G, b.G, strength), Mix(a.B, b.B, strength));
            }
        });
    }

    private static byte Mix(byte a, byte b, float t) => (byte)(a + (b - a) * t + 0.5f);

    // Returns a graded copy.
    public Image<Rgb24> Render(Image<Rgb24> source, SkinMask? skin = null, bool clean = true)
    {
        var copy = source.Clone();
        Apply(copy, skin: skin, clean: clean);
        return copy;
    }
}
