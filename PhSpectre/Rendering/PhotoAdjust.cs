using System.Text.Json.Serialization;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Rendering;

public sealed partial record PhotoAdjust
{
    public const float MaxStraighten = 15f;
    public const float MaxExposure = 5f;
    public const float MaxWhiteBalance = 200f;
    public const float MaxZoom = 4f;

    public int Quarter { get; init; }
    // Mirrors the finished frame: rotation, straighten and pan are all measured before it.
    public bool FlipHorizontal { get; init; }
    public bool FlipVertical { get; init; }
    public float Straighten { get; init; }
    public double? Aspect { get; init; }
    public float Zoom { get; init; } = 1f;
    public float Exposure { get; init; }
    public float PanX { get; init; }
    public float PanY { get; init; }
    public float Distortion { get; init; }
    public float KeystoneV { get; init; }
    public float KeystoneH { get; init; }
    public LensProfile? Profile { get; init; }

    public float Contrast { get; init; }
    public float Highlights { get; init; }
    public float Shadows { get; init; }
    public float Whites { get; init; }
    public float Blacks { get; init; }
    public LevelPoints? Points { get; init; }
    public float Saturation { get; init; }
    public float Vibrance { get; init; }
    public float Temperature { get; init; }
    public float Tint { get; init; }
    public float Sharpness { get; init; }
    public float Clarity { get; init; }
    public float Texture { get; init; }
    public float Dehaze { get; init; }
    public float Defringe { get; init; }
    public ColorGrade? Grade { get; init; }
    public HealSet? Spots { get; init; }
    public float Vignette { get; init; }
    public float Grain { get; init; }
    public float Glow { get; init; }
    public float Halation { get; init; }
    public ColorMix? Mix { get; init; }
    public ColorReplace? Replace { get; init; }
    public float AiDenoise { get; init; }
    public float NoiseLuma { get; init; }
    public float NoiseColor { get; init; }
    public float SkinSmoothing { get; init; }
    public float BackgroundBlur { get; init; }
    public float BackgroundLight { get; init; }
    public float BackgroundSaturation { get; init; }

    public static readonly (string Label, double? Ratio)[] CropChoices =
    [
        ("Original", null), ("1:1", 1.0), ("4:5", 4.0 / 5), ("5:4", 5.0 / 4), ("3:2", 3.0 / 2), ("2:3", 2.0 / 3),
        ("16:9", 16.0 / 9), ("9:16", 9.0 / 16)
    ];

    public PhotoAdjust Normalized() => this with
    {
        Quarter = ((Quarter % 4) + 4) % 4,
        Straighten = Math.Clamp(float.IsFinite(Straighten) ? Straighten : 0f, -MaxStraighten, MaxStraighten),
        Aspect = Aspect is { } a && double.IsFinite(a) && a > 0 ? Math.Clamp(a, PhotoFrame.MinAspect, PhotoFrame.MaxAspect) : null,
        Zoom = Math.Clamp(float.IsFinite(Zoom) ? Zoom : 1f, 1f, MaxZoom),
        Exposure = Math.Clamp(float.IsFinite(Exposure) ? Exposure : 0f, -MaxExposure, MaxExposure),
        PanX = Math.Clamp(float.IsFinite(PanX) ? PanX : 0f, -MaxZoom, MaxZoom),
        PanY = Math.Clamp(float.IsFinite(PanY) ? PanY : 0f, -MaxZoom, MaxZoom),
        Distortion = Math.Clamp(float.IsFinite(Distortion) ? Distortion : 0f, -LensWarp.MaxDistortion, LensWarp.MaxDistortion),
        KeystoneV = Math.Clamp(float.IsFinite(KeystoneV) ? KeystoneV : 0f, -LensWarp.MaxKeystone, LensWarp.MaxKeystone),
        KeystoneH = Math.Clamp(float.IsFinite(KeystoneH) ? KeystoneH : 0f, -LensWarp.MaxKeystone, LensWarp.MaxKeystone),
        Contrast = Slider(Contrast), Highlights = Slider(Highlights), Shadows = Slider(Shadows), Whites = Slider(Whites), Blacks = Slider(Blacks),
        Saturation = Slider(Saturation), Vibrance = Slider(Vibrance),
        Temperature = Slider(Temperature, -MaxWhiteBalance, MaxWhiteBalance), Tint = Slider(Tint, -MaxWhiteBalance, MaxWhiteBalance),
        Points = LevelPoints.Normalize(Points),
        Vignette = Slider(Vignette), Sharpness = Slider(Sharpness, 0f), Clarity = Slider(Clarity), Texture = Slider(Texture), Dehaze = Slider(Dehaze), Defringe = Slider(Defringe, 0f), Grain = Slider(Grain, 0f),
        Glow = Slider(Glow, 0f), Halation = Slider(Halation, 0f),
        AiDenoise = Slider(AiDenoise, 0f), NoiseLuma = Slider(NoiseLuma, 0f), NoiseColor = Slider(NoiseColor, 0f), SkinSmoothing = Slider(SkinSmoothing, 0f),
        BackgroundBlur = Slider(BackgroundBlur, 0f), BackgroundLight = Slider(BackgroundLight), BackgroundSaturation = Slider(BackgroundSaturation),
        Mix = ColorMix.Normalize(Mix),
        Replace = ColorReplace.Normalize(Replace),
        Grade = ColorGrade.Normalize(Grade),
        Spots = HealSet.Normalize(Spots),
        Profile = Profile?.Normalized(),
    };

    private static float Slider(float v, float min = -100f, float max = 100f) => Math.Clamp(float.IsFinite(v) ? v : 0f, min, max);

    [JsonIgnore] public bool HasGeometry => Normalized() is { FlipHorizontal: true } or { FlipVertical: true } or { Quarter: not 0 } or { Straighten: not 0f } or { Aspect: not null } or { Zoom: > 1f } or { PanX: not 0f } or { PanY: not 0f };
    [JsonIgnore] public bool HasLens => Normalized() is { Distortion: not 0f } or { KeystoneV: not 0f } or { KeystoneH: not 0f } or { Profile.Distorts: true };
    [JsonIgnore] public bool HasLensProfile => Normalized().Profile is not null;
    [JsonIgnore] public bool HasExposure => Normalized().Exposure != 0f;
    [JsonIgnore] public bool HasTone => Normalized() is { Exposure: not 0f } or { Contrast: not 0f } or { Highlights: not 0f } or { Shadows: not 0f }
        or { Whites: not 0f } or { Blacks: not 0f } or { Saturation: not 0f } or { Vibrance: not 0f } or { Temperature: not 0f }
        or { Tint: not 0f } or { Sharpness: not 0f } or { Clarity: not 0f } or { Texture: not 0f } or { Dehaze: not 0f } or { Defringe: not 0f } or { Vignette: not 0f } or { Grain: not 0f }
        or { Glow: not 0f } or { Halation: not 0f } or { Mix.IsNeutral: false } or { Replace.IsNeutral: false } or { Grade.IsNeutral: false } or { Points: not null };
    [JsonIgnore] public bool HasLight => Normalized() is { Exposure: not 0f } or { Contrast: not 0f } or { Highlights: not 0f } or { Shadows: not 0f } or { Whites: not 0f } or { Blacks: not 0f } or { Points: not null };
    [JsonIgnore] public bool HasColor => Normalized() is { Saturation: not 0f } or { Vibrance: not 0f } or { Temperature: not 0f } or { Tint: not 0f } or { Mix.IsNeutral: false } or { Replace.IsNeutral: false } or { Grade.IsNeutral: false };
    [JsonIgnore] public bool HasEffects => Normalized() is { Sharpness: not 0f } or { Clarity: not 0f } or { Texture: not 0f } or { Dehaze: not 0f } or { Defringe: not 0f } or { Vignette: not 0f } or { Grain: not 0f } or { Glow: not 0f } or { Halation: not 0f } or { NoiseLuma: not 0f } or { NoiseColor: not 0f } or { SkinSmoothing: not 0f } || HasBackground || HasAiDenoise;
    [JsonIgnore] public bool HasAiDenoise => Normalized() is { AiDenoise: > 0f };
    [JsonIgnore] public bool HasNoiseReduction => Normalized() is { NoiseLuma: > 0f } or { NoiseColor: > 0f };
    [JsonIgnore] public bool HasSkinSmoothing => Normalized() is { SkinSmoothing: > 0f };
    [JsonIgnore] public bool HasBackground => Normalized() is { BackgroundBlur: > 0f } or { BackgroundLight: not 0f } or { BackgroundSaturation: not 0f };
    [JsonIgnore] public bool NeedsMask => HasSkinSmoothing || HasBackground;
    [JsonIgnore] public bool HasCleaning => HasNoiseReduction || HasSkinSmoothing || HasBackground;
    [JsonIgnore] public bool HasSpots => Normalized().Spots != null;
    [JsonIgnore] public bool IsNoOp => !HasGeometry && !HasLens && !HasLensProfile && !HasTone && !HasCleaning && !HasAiDenoise && !HasSpots;

    public PhotoAdjust CleaningOnly() => new()
    {
        NoiseLuma = NoiseLuma, NoiseColor = NoiseColor, SkinSmoothing = SkinSmoothing,
        BackgroundBlur = BackgroundBlur, BackgroundLight = BackgroundLight, BackgroundSaturation = BackgroundSaturation, Spots = Spots
    };
    public PhotoAdjust WithoutCleaning() => this with
    {
        AiDenoise = 0, NoiseLuma = 0, NoiseColor = 0, SkinSmoothing = 0, BackgroundBlur = 0, BackgroundLight = 0, BackgroundSaturation = 0, Spots = null
    };

    public PhotoAdjust GeometryOnly() => new()
    {
        Quarter = Quarter, FlipHorizontal = FlipHorizontal, FlipVertical = FlipVertical, Straighten = Straighten, Aspect = Aspect, Zoom = Zoom, PanX = PanX, PanY = PanY,
        Distortion = Distortion, KeystoneV = KeystoneV, KeystoneH = KeystoneH, Profile = Profile
    };

    public PhotoAdjust WithoutTone() => this with
    {
        Exposure = 0, Contrast = 0, Highlights = 0, Shadows = 0, Whites = 0, Blacks = 0, Saturation = 0, Vibrance = 0,
        Temperature = 0, Tint = 0, Sharpness = 0, Clarity = 0, Texture = 0, Dehaze = 0, Defringe = 0, Vignette = 0, Grain = 0, Glow = 0, Halation = 0, Mix = null, Replace = null, Grade = null,
        Points = null
    };
    public PhotoAdjust ToneOnly() => new()
    {
        Exposure = Exposure, Contrast = Contrast, Highlights = Highlights, Shadows = Shadows, Whites = Whites, Blacks = Blacks,
        Saturation = Saturation, Vibrance = Vibrance, Temperature = Temperature, Tint = Tint, Sharpness = Sharpness, Clarity = Clarity, Texture = Texture, Dehaze = Dehaze, Defringe = Defringe, Vignette = Vignette, Grain = Grain, Glow = Glow, Halation = Halation, Mix = Mix, Replace = Replace, Grade = Grade, Points = Points
    };

    public (int Width, int Height) OutputSize(int photoW, int photoH)
    {
        var a = Normalized();
        int w = a.Quarter % 2 == 1 ? photoH : photoW;
        int h = a.Quarter % 2 == 1 ? photoW : photoH;
        return GeometryPlan.CropSize(w, h, a);
    }

    public (float X, float Y) ClampedPan(int photoW, int photoH)
    {
        var a = Normalized();
        var plan = GeometryPlan.For(a, photoW, photoH);
        return (plan.CropWidth == 0 ? 0f : (float)(plan.Dx / plan.CropWidth), plan.CropHeight == 0 ? 0f : (float)(plan.Dy / plan.CropHeight));
    }

    public Image<Rgb24> Render(Image<Rgb24> photo, SkinMask? skin = null, Action<Image<Rgb24>>? alsoClean = null, FramePart? frame = null)
    {
        ArgumentNullException.ThrowIfNull(photo);
        return RenderOwned(photo.Clone(), skin, alsoClean, frame: frame);
    }

    internal Image<Rgb24> RenderOwned(Image<Rgb24> owned, SkinMask? skin = null, Action<Image<Rgb24>>? alsoClean = null,
        NoiseReduction.NoiseProfile? noise = null, FramePart? frame = null, float denoised = 0f)
    {
        var a = Normalized();
        var img = owned;
        try
        {
            a.Profile?.Brighten(img, 0, 0, img.Width, img.Height);
            a.Spots?.Apply(img, 0, 0, img.Width, img.Height);
            a.Clean(ref img, noise, skin);
            alsoClean?.Invoke(img);
            if (a.HasLens)
            {
                // One resampling for lens and geometry together, as the zoomed view does: two in a row soften the export.
                var map = GeometryMap.For(a, img.Width, img.Height);
                var warped = PhotoPart.Resample(img, Point.Empty, map, LensWarp.For(a, img.Width, img.Height),
                    new Rectangle(0, 0, map.Width, map.Height), smooth: true);
                img.Dispose();
                img = warped;
            }
            else if (a.HasGeometry)
            {
                var plan = GeometryPlan.For(a, img.Width, img.Height);
                if (a.Quarter != 0)
                    img.Mutate(x => x.Rotate(a.Quarter switch { 1 => RotateMode.Rotate90, 2 => RotateMode.Rotate180, _ => RotateMode.Rotate270 }));
                if (plan.Region is { } region) img.Mutate(x => x.Crop(region).Rotate(a.Straighten));
                else if (a.Straighten != 0f) img.Mutate(x => x.Rotate(a.Straighten));
                var crop = plan.CropOf(img.Width, img.Height);
                if (crop.Width != img.Width || crop.Height != img.Height) img.Mutate(x => x.Crop(crop));
                if (a.FlipHorizontal) img.Mutate(x => x.Flip(FlipMode.Horizontal));
                if (a.FlipVertical) img.Mutate(x => x.Flip(FlipMode.Vertical));
            }
            ApplyTone(img, a, frame: frame, denoised: denoised);
            return img;
        }
        catch { img.Dispose(); throw; }
    }

    public Image<Rgb24> RenderDetail(Image<Rgb24> piece, int photoLongSide, NoiseReduction.NoiseProfile profile, SkinMask? skin = null,
        Action<Image<Rgb24>>? alsoClean = null)
    {
        ArgumentNullException.ThrowIfNull(piece);
        var a = Normalized();
        var img = piece.Clone();
        try
        {
            a.Clean(ref img, profile, skin);
            alsoClean?.Invoke(img);
            ApplyTone(img, a with { Glow = 0, Halation = 0, Vignette = 0, Grain = 0 }, photoLongSide);
            return img;
        }
        catch { img.Dispose(); throw; }
    }

    // Vignette and grain go on after the masks: a local exposure or sharpening must not brighten or sharpen the grain.
    public PhotoAdjust WithoutFinish() => this with { Vignette = 0, Grain = 0 };

    public void FinishInPlace(Image<Rgb24> img, int photoLongSide, FramePart? frame = null)
    {
        var a = Normalized();
        if (a.Vignette != 0f || a.Grain > 0f)
            ApplyVignetteGrain(img, a.Vignette / 100f, a.Grain / 100f,
                FilmGrain.CellSize(photoLongSide > 0 ? photoLongSide : Math.Max(img.Width, img.Height)), frame);
    }

    internal void ToneInPlace(Image<Rgb24> img, bool wholeFrameEffects, int photoLongSide, FramePart? frame = null, float denoised = 0f)
    {
        var a = Normalized();
        if (!wholeFrameEffects) a = a with { Glow = 0, Halation = 0, Vignette = 0, Grain = 0 };
        ApplyTone(img, a, photoLongSide, frame, denoised);
    }

    internal void CleanInPlace(Image<Rgb24> img, NoiseReduction.NoiseProfile? profile, SkinMask? skin)
    {
        var a = Normalized();
        if (a.HasNoiseReduction)
        {
            using var cleaned = NoiseReduction.Apply(img, a.NoiseLuma, a.NoiseColor, profile: profile);
            for (int y = 0; y < img.Height; y++)
                cleaned.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span.CopyTo(img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span);
        }
        if (a.HasSkinSmoothing) SkinRetouch.Apply(img, a.SkinSmoothing / 100f, skin);
        if (a.HasBackground) Rendering.BackgroundBlur.Apply(img, a.BackgroundBlur, a.BackgroundLight, a.BackgroundSaturation, skin);
    }

    private void Clean(ref Image<Rgb24> img, NoiseReduction.NoiseProfile? profile, SkinMask? skin)
    {
        if (HasNoiseReduction)
        {
            var cleaned = NoiseReduction.Apply(img, NoiseLuma, NoiseColor, profile: profile);
            img.Dispose();
            img = cleaned;
        }
        if (HasSkinSmoothing) SkinRetouch.Apply(img, SkinSmoothing / 100f, skin);
        if (HasBackground) Rendering.BackgroundBlur.Apply(img, BackgroundBlur, BackgroundLight, BackgroundSaturation, skin);
    }

    internal delegate void RowTone(Span<Rgb24> row);

    internal RowTone? ToneRows()
    {
        bool light = Contrast != 0f || Highlights != 0f || Shadows != 0f || Whites != 0f || Blacks != 0f;
        bool colour = Saturation != 0f || Vibrance != 0f;
        bool wbOn = Temperature != 0f || Tint != 0f;
        if (!light && !colour && !wbOn && Points == null) return Exposure != 0f ? ExposureRows(Exposure) : null;
        var gain = ToneMath.WhiteBalanceGain(Temperature, Tint) * MathF.Pow(2f, Exposure);
        var settings = new ToneMath.ToneSettings(gain, gain != System.Numerics.Vector3.One || Points != null, light, colour, Contrast / 100f,
            Highlights / 100f, Shadows / 100f, Whites / 100f, Blacks / 100f, Saturation / 100f, Vibrance / 100f, Points: Points);
        return row => ToneMath.ToneRow(row, settings);
    }

    private static void ApplyTone(Image<Rgb24> img, PhotoAdjust a, int photoLongSide = 0, FramePart? frame = null, float denoised = 0f)
    {
        if (a.ToneRows() is { } tone)
            Parallel.For(0, img.Height, y => tone(img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span));
        if (a.Mix is { IsNeutral: false } mix) ColorGrading.LutApplier.Apply(img, mix.Lut);
        a.Replace?.Apply(img);
        a.Grade?.Apply(img);
        int longSide = photoLongSide > 0 ? photoLongSide : Math.Max(img.Width, img.Height);
        var origin = frame is { Records: false } ? frame.Area.Location : Point.Empty;
        if (a.Dehaze != 0f) AddDehaze(img, a.Dehaze / 100f, longSide, origin);
        if (a.Defringe > 0f) Fringe.Remove(img, a.Defringe / 100f, longSide);
        if (a.Texture != 0f) AddTexture(img, a.Texture / 100f, longSide);
        if (a.Clarity != 0f) AddClarity(img, a.Clarity / 100f, longSide, origin);
        if (a.Sharpness > 0f) Sharpen(img, a.Sharpness / 100f, photoLongSide > 0 ? photoLongSide : Math.Max(img.Width, img.Height), denoised);
        LightEffects.Apply(img, a.Glow / 100f, a.Halation / 100f, frame);
        a.FinishInPlace(img, photoLongSide, frame);
    }

    private const float ClarityMinSigma = 2f, ClarityLongSideShare = 200f;
    private const float SharpenMinSigma = 0.6f, SharpenMaxSigma = 1f, SharpenLongSideShare = 2200f, SharpenGain = 1.5f;
    private const float VignetteStart = 0.2f, VignetteStartSpan = 0.6f, VignetteStrength = 0.8f, GrainStrength = 0.6f;

    internal static float ClaritySigma(int photoLongSide) => Math.Max(ClarityMinSigma, photoLongSide / ClarityLongSideShare);

    internal static float SharpenSigma(int photoLongSide) => Math.Clamp(photoLongSide / SharpenLongSideShare, SharpenMinSigma, SharpenMaxSigma);

    private static float MidtoneWeight(float luma) => 4f * luma * (1f - luma);

    private const float TextureMinSigma = 0.8f, TextureLongSideShare = 800f, TextureGain = 0.8f;
    private const float DehazeMinSigma = 8f, DehazeLongSideShare = 60f, DehazeLightest = 0.3f, DehazeAir = 0.88f;
    private const float DehazeEdgeEps = 1e-2f, ClarityRadiusShare = 1.2f, ClarityEdgeEps = 1e-2f, ClarityGain = 1.5f;

    internal static float TextureSigma(int photoLongSide) => Math.Max(TextureMinSigma, photoLongSide / TextureLongSideShare);

    internal static float DehazeSigma(int photoLongSide) => Math.Max(DehazeMinSigma, photoLongSide / DehazeLongSideShare);

    internal static void AddTexture(Image<Rgb24> img, float amount, int photoLongSide) =>
        Unsharp(img, TextureSigma(photoLongSide), amount * TextureGain, midtones: true);

    internal static void AddDehaze(Image<Rgb24> img, float amount, int photoLongSide, Point origin = default)
    {
        // The guided filter keeps the veil from spilling across edges, which is what drew halos along skylines.
        var veil = amount > 0f
            ? GuidedGrid.Fit(img, GuidedGrid.Darkest, Math.Max(1, (int)DehazeSigma(photoLongSide)), DehazeEdgeEps, origin)
            : null;
        float omega = 0.85f * Math.Abs(amount);
        Parallel.For(0, img.Height, y =>
        {
            var row = img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < row.Length; x++)
            {
                var c = new System.Numerics.Vector3(row[x].R, row[x].G, row[x].B) / 255f;
                if (veil != null)
                {
                    float t = Math.Max(1f - omega * Math.Clamp(veil.Smooth(x, y, GuidedGrid.Luma(row[x]), origin), 0f, 1f), DehazeLightest);
                    c = (c - System.Numerics.Vector3.One) / t + System.Numerics.Vector3.One;
                }
                else
                {
                    float t = 1f - omega * 0.5f;
                    c = c * t + new System.Numerics.Vector3(DehazeAir) * (1f - t);
                }
                row[x] = new Rgb24(ToneMath.ToByte(c.X), ToneMath.ToByte(c.Y), ToneMath.ToByte(c.Z));
            }
        });
    }

    internal static void AddClarity(Image<Rgb24> img, float amount, int photoLongSide, Point origin = default)
    {
        // An edge-aware base keeps strong edges out of the boosted detail, so they get no bright and dark rims.
        int radius = Math.Max(1, (int)(ClaritySigma(photoLongSide) * ClarityRadiusShare));
        var grid = GuidedGrid.Fit(img, GuidedGrid.Luma, radius, ClarityEdgeEps, origin);
        Parallel.For(0, img.Height, y =>
        {
            var row = img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < row.Length; x++)
            {
                var p = row[x];
                float l = GuidedGrid.Luma(p);
                float detail = (l - grid.Smooth(x, y, l, origin)) * 255f * amount * ClarityGain * MidtoneWeight(l);
                row[x] = new Rgb24(ToneMath.ToByte((p.R + detail) / 255f), ToneMath.ToByte((p.G + detail) / 255f), ToneMath.ToByte((p.B + detail) / 255f));
            }
        });
    }

    internal static void Sharpen(Image<Rgb24> img, float amount, int photoLongSide, float denoised = 0f) =>
        Unsharp(img, SharpenSigma(photoLongSide), amount * SharpenGain, midtones: false, coring: SharpenCoring(denoised));

    // Sharpening ignores brightness differences below this many levels so it does not amplify noise; a denoised photo has less to ignore.
    internal static float SharpenCoring(float denoised) => 2f - 1.5f * Math.Clamp(denoised, 0f, 1f);

    private static float Core(float d, float t) => d > t ? d - t : d < -t ? d + t : 0f;

    private static void Unsharp(Image<Rgb24> img, float sigma, float amount, bool midtones, float? coring = null)
    {
        using var blur = img.Clone(x => x.GaussianBlur(sigma));
        Parallel.For(0, img.Height, y =>
        {
            var row = img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            var bl = blur.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < row.Length; x++)
            {
                var p = row[x]; var b = bl[x];
                float k = amount;
                if (midtones)
                {
                    float luma = ToneMath.Luma(new System.Numerics.Vector3(p.R, p.G, p.B)) / 255f;
                    k *= MidtoneWeight(luma);
                }
                if (coring is { } core)
                {
                    float d = Core(0.299f * (p.R - b.R) + 0.587f * (p.G - b.G) + 0.114f * (p.B - b.B), core) * k;
                    row[x] = new Rgb24(ToneMath.ToByte((p.R + d) / 255f), ToneMath.ToByte((p.G + d) / 255f), ToneMath.ToByte((p.B + d) / 255f));
                    continue;
                }
                float detail = (0.299f * (p.R - b.R) + 0.587f * (p.G - b.G) + 0.114f * (p.B - b.B)) * k;
                row[x] = new Rgb24(ToneMath.ToByte((p.R + detail) / 255f), ToneMath.ToByte((p.G + detail) / 255f), ToneMath.ToByte((p.B + detail) / 255f));
            }
        });
    }

    internal static void ApplyVignetteGrain(Image<Rgb24> img, float vig, float grain, float grainCell, FramePart? frame, float midpoint = 0.5f)
    {
        var (w, h, left, top) = frame is { Records: false }
            ? (frame.Frame.Width, frame.Frame.Height, frame.Area.X, frame.Area.Y)
            : (img.Width, img.Height, 0, 0);
        float cx = (w - 1) / 2f, cy = (h - 1) / 2f, inv = 1f / MathF.Sqrt(cx * cx + cy * cy + 1e-6f);
        float start = VignetteStart + VignetteStartSpan * midpoint;
        Parallel.For(0, img.Height, y =>
        {
            var row = img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < row.Length; x++)
            {
                var c = new System.Numerics.Vector3(row[x].R, row[x].G, row[x].B) / 255f;
                if (vig != 0f)
                {
                    float dx = left + x - cx, dy = top + y - cy;
                    float t = ToneMath.Smooth(start, 1f, MathF.Sqrt(dx * dx + dy * dy) * inv) * VignetteStrength;
                    c = vig < 0 ? c * (1f + vig * t) : c + (System.Numerics.Vector3.One - c) * (vig * t);
                }
                if (grain > 0f)
                {
                    float luma = ToneMath.Luma(c);
                    c += new System.Numerics.Vector3(FilmGrain.Sample(left + x, top + y, grainCell) * grain * GrainStrength * MidtoneWeight(luma));
                }
                row[x] = new Rgb24(ToneMath.ToByte(c.X), ToneMath.ToByte(c.Y), ToneMath.ToByte(c.Z));
            }
        });
    }

    private static RowTone ExposureRows(float stops)
    {
        var table = new byte[256];
        float gain = MathF.Pow(2f, stops);
        for (int i = 0; i < 256; i++)
        {
            float lin = ToneMath.Shoulder(ToneMath.Decode[i] * gain, gain);
            table[i] = (byte)Math.Clamp((int)MathF.Round(ToneMath.LinearToSrgb(Math.Min(lin, 1f)) * 255f), 0, 255);
        }
        return row =>
        {
            for (int x = 0; x < row.Length; x++)
                row[x] = new Rgb24(table[row[x].R], table[row[x].G], table[row[x].B]);
        };
    }
}
