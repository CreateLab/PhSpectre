using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using global::Avalonia.Threading;
using PhSpectre.Avalonia.ViewModels;
using PhSpectre.ColorGrading;
using PhSpectre.Masking;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Avalonia.Services;

public sealed record AutomationState(
    string? Folder, IReadOnlyList<string> Photos, string? Selected, bool EditMode, bool PhotoLoaded,
    string? Look, double LookStrength, bool CanUndo, bool CanRedo, bool Exporting, int? Iso = null, bool AiDenoiseAvailable = false);

public sealed record AutomationFraming(
    AutomationAdjustments Adjustments, IReadOnlyDictionary<string, double> MaskBox, bool Fits, string? Note);

public sealed record AutomationNoise(
    int? Iso, double LumaSigma, double ChromaSigma, string Level, bool AiDenoiseAvailable,
    IReadOnlyDictionary<string, double> Suggested, string Advice);

public sealed record AutomationRank(
    int Rank, int Index, string Name, int? Score, int? Sharpness, int? Exposure, int? Noise, int? Iso, bool? Faces);

public sealed record AutomationLook(string Id, string Name, string Kind, string Category, bool Active);

public sealed record AutomationHistogram(
    string Of, double MeanBrightness, IReadOnlyDictionary<string, double> Percentiles, double ShadowClippingPercent,
    double HighlightClippingPercent, IReadOnlyList<double> BrightnessBins, IReadOnlyDictionary<string, double> MeanRgb);

public sealed record AutomationMask(int Index, string Name, bool Enabled, bool Invert, double Amount, IReadOnlyDictionary<string, double> Values, string? Warning,
    IReadOnlyDictionary<string, double>? Shape = null, double? CoveragePercent = null, double Softness = 0,
    IReadOnlyDictionary<string, double>? Box = null);

public sealed record AutomationAdjustments(
    IReadOnlyDictionary<string, double> Values, string Crop, IReadOnlyList<string> CropChoices,
    IReadOnlyDictionary<string, double> Hsl, IReadOnlyDictionary<string, double>? Replace, IReadOnlyDictionary<string, IReadOnlyList<double[]>> Curves,
    IReadOnlyDictionary<string, double>? Grade = null);

public sealed partial class AppAutomation(MainWindowViewModel main)
{
    public const int DefaultPreviewSide = 1024;
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    private sealed record Knob(string Name, double Min, double Max, Func<PhotoAdjust, float> Get, Func<PhotoAdjust, float, PhotoAdjust> Set);

    private static readonly Knob[] Knobs =
    [
        new("exposure", -PhotoAdjust.MaxExposure, PhotoAdjust.MaxExposure, a => a.Exposure, (a, v) => a with { Exposure = v }),
        new("contrast", -100, 100, a => a.Contrast, (a, v) => a with { Contrast = v }),
        new("highlights", -100, 100, a => a.Highlights, (a, v) => a with { Highlights = v }),
        new("shadows", -100, 100, a => a.Shadows, (a, v) => a with { Shadows = v }),
        new("whites", -100, 100, a => a.Whites, (a, v) => a with { Whites = v }),
        new("blacks", -100, 100, a => a.Blacks, (a, v) => a with { Blacks = v }),
        new("saturation", -100, 100, a => a.Saturation, (a, v) => a with { Saturation = v }),
        new("vibrance", -100, 100, a => a.Vibrance, (a, v) => a with { Vibrance = v }),
        new("temperature", -100, 100, a => a.Temperature, (a, v) => a with { Temperature = v }),
        new("tint", -100, 100, a => a.Tint, (a, v) => a with { Tint = v }),
        new("sharpness", 0, 100, a => a.Sharpness, (a, v) => a with { Sharpness = v }),
        new("clarity", -100, 100, a => a.Clarity, (a, v) => a with { Clarity = v }),
        new("texture", -100, 100, a => a.Texture, (a, v) => a with { Texture = v }),
        new("dehaze", -100, 100, a => a.Dehaze, (a, v) => a with { Dehaze = v }),
        new("defringe", 0, 100, a => a.Defringe, (a, v) => a with { Defringe = v }),
        new("vignette", -100, 100, a => a.Vignette, (a, v) => a with { Vignette = v }),
        new("grain", 0, 100, a => a.Grain, (a, v) => a with { Grain = v }),
        new("glow", 0, 100, a => a.Glow, (a, v) => a with { Glow = v }),
        new("halation", 0, 100, a => a.Halation, (a, v) => a with { Halation = v }),
        new("noise_luma", 0, 100, a => a.NoiseLuma, (a, v) => a with { NoiseLuma = v }),
        new("noise_color", 0, 100, a => a.NoiseColor, (a, v) => a with { NoiseColor = v }),
        new("ai_denoise", 0, 100, a => a.AiDenoise, (a, v) => a with { AiDenoise = v }),
        new("skin_smoothing", 0, 100, a => a.SkinSmoothing, (a, v) => a with { SkinSmoothing = v }),
        new("background_blur", 0, 100, a => a.BackgroundBlur, (a, v) => a with { BackgroundBlur = v }),
        new("background_light", -100, 100, a => a.BackgroundLight, (a, v) => a with { BackgroundLight = v }),
        new("background_saturation", -100, 100, a => a.BackgroundSaturation, (a, v) => a with { BackgroundSaturation = v }),
        new("straighten", -PhotoAdjust.MaxStraighten, PhotoAdjust.MaxStraighten, a => a.Straighten, (a, v) => a with { Straighten = v }),
        new("zoom", 1, PhotoAdjust.MaxZoom, a => a.Zoom, (a, v) => a with { Zoom = v }),
        new("pan_x", -PhotoAdjust.MaxZoom, PhotoAdjust.MaxZoom, a => a.PanX, (a, v) => a with { PanX = v }),
        new("pan_y", -PhotoAdjust.MaxZoom, PhotoAdjust.MaxZoom, a => a.PanY, (a, v) => a with { PanY = v }),
        new("distortion", -LensWarp.MaxDistortion, LensWarp.MaxDistortion, a => a.Distortion, (a, v) => a with { Distortion = v }),
        new("keystone_v", -LensWarp.MaxKeystone, LensWarp.MaxKeystone, a => a.KeystoneV, (a, v) => a with { KeystoneV = v }),
        new("keystone_h", -LensWarp.MaxKeystone, LensWarp.MaxKeystone, a => a.KeystoneH, (a, v) => a with { KeystoneH = v }),
    ];

    public static IReadOnlyList<string> AdjustmentNames { get; } = Knobs.Select(k => k.Name).ToList();

    private SettingsViewModel Settings => main.Settings;
    private ProcessViewModel Process => main.Settings.Process;

    private static Task<T> OnUi<T>(Func<T> work) => Dispatcher.UIThread.InvokeAsync(work).GetTask();
    private static Task OnUiAsync(Func<Task> work) => Dispatcher.UIThread.InvokeAsync(work);
    private static Task OnUi(Action work) => Dispatcher.UIThread.InvokeAsync(work).GetTask();

    public async Task<AutomationState> GetState()
    {
        await OnUiAsync(Process.CheckAiDenoiseAsync);
        return await OnUi(State);
    }

    private AutomationState State()
    {
        var p = Process;
        var active = p.Items.FirstOrDefault(i => i.IsActive && i.Entry.Kind != GradeKind.Look) ?? p.Items.FirstOrDefault(i => i.IsActive);
        return new AutomationState(
            main.Files.Count == 0 ? null : Path.GetDirectoryName(main.Files[0].FullPath),
            main.Files.Select(f => f.FileName).ToList(),
            main.SelectedFile?.FileName,
            Settings.IsProcessMode,
            p.HasPhoto,
            active?.Name,
            active == null ? 0 : p.Amount,
            p.CanUndo, p.CanRedo, p.IsExporting, IsoOf(p.LoadedPath), p.ShowAiDenoise);
    }

    private string? _isoPath;
    private int? _iso;

    private int? IsoOf(string? path)
    {
        if (path == null) return null;
        if (_isoPath != path) { _iso = PhSpectre.Services.ImageLoader.ReadIso(path); _isoPath = path; }
        return _iso;
    }

    private const double MaxSuggestedAiDenoise = 70;

    public async Task<AutomationNoise> MeasureNoise()
    {
        await OnUi(RequirePhoto);
        await OnUiAsync(Process.CheckAiDenoiseAsync);
        var (path, iso, ai, zoom) = await OnUi(() =>
        {
            RequirePhoto();
            return (Process.LoadedPath!, IsoOf(Process.LoadedPath), Process.ShowAiDenoise, (double)Process.Adjust.Value.Zoom);
        });
        var profile = await Task.Run(() =>
        {
            using var photo = FastDecode.LoadUpright(path);
            return NoiseReduction.Measure(photo);
        });
        double luma = Math.Round(profile.Luma, 2), chroma = Math.Round(profile.Chroma, 2);
        string level = luma < 1.8 ? "low" : luma < 3.5 ? "moderate" : luma < 6 ? "high" : "very high";
        double aiSuggestion = Math.Clamp(Math.Round((luma * 11 + (zoom - 1) * 8 + 15) / 5) * 5, 0, MaxSuggestedAiDenoise);
        var suggested = new Dictionary<string, double>
        {
            ["ai_denoise"] = ai ? aiSuggestion : 0,
            ["noise_luma"] = ai ? 0 : Math.Clamp(Math.Round(luma * 8 / 5) * 5, 0, 60),
            ["noise_color"] = Math.Clamp(Math.Round(chroma / 2 / 5) * 5, 0, 60),
        };
        string advice = ai
            ? $"Use ai_denoise about {aiSuggestion:0} (never above {MaxSuggestedAiDenoise:0}: at 100 it repaints detail) before sharpening, and judge it with get_detail_preview, not get_preview. Do not add grain."
            : "AI denoise is not available on this computer: use noise_luma and noise_color instead, and keep sharpness low.";
        return new AutomationNoise(iso, luma, chroma, level, ai, suggested, advice);
    }

    public async Task<(byte[] Bytes, string MimeType)> DetailPreview(string? mask, IReadOnlyDictionary<string, double>? region, int size)
    {
        if (mask != null && region is { Count: > 0 }) throw new InvalidOperationException("Pass either a mask or a region, not both.");
        await Settle();
        var render = await OnUi(() => { RequirePhoto(); return Process.PrepareFullRender() ?? throw new InvalidOperationException("No photo is loaded."); });
        (double L, double T, double R, double B)? box = mask != null ? await BoxOfMask(mask) : null;
        using var image = await Task.Run(render);
        int side = Math.Clamp(size, 256, 1600);
        Rectangle area;
        if (box is { } b)
        {
            int cx = (int)((b.L + b.R) / 2 * image.Width), cy = (int)((b.T + b.B) / 2 * image.Height);
            int w = Math.Min(image.Width, side), h = Math.Min(image.Height, side);
            area = new Rectangle(Math.Clamp(cx - w / 2, 0, image.Width - w), Math.Clamp(cy - h / 2, 0, image.Height - h), w, h);
        }
        else if (AutomationImages.RegionOf(region, image.Width, image.Height) is { } r) area = r;
        else
        {
            int w = Math.Min(image.Width, side), h = Math.Min(image.Height, side);
            area = new Rectangle((image.Width - w) / 2, (image.Height - h) / 2, w, h);
        }
        using var piece = image.Clone(c => c.Crop(area));
        return await Task.Run(() => AutomationImages.Encode(piece, side, true));
    }

    public async Task<AutomationState> OpenFolder(string path)
    {
        if (!Directory.Exists(path)) throw new InvalidOperationException($"Folder not found: {path}");
        await OnUi(() => { EnsureEditing(); main.LoadFolder(path); });
        await WaitForPhoto();
        return await GetState();
    }

    public async Task<AutomationState> SelectPhoto(string? name, int? index)
    {
        await OnUi(() =>
        {
            EnsureEditing();
            var files = main.Files;
            if (files.Count == 0) throw new InvalidOperationException("No folder is open.");
            var file = name != null
                ? files.FirstOrDefault(f => string.Equals(f.FileName, name, StringComparison.OrdinalIgnoreCase))
                : index is >= 1 && index <= files.Count ? files[index.Value - 1] : null;
            if (file == null) throw new InvalidOperationException("Photo not found. Use get_state to see the list; index is 1-based.");
            main.SelectedFile = file;
            Process.Refresh();
        });
        await WaitForPhoto();
        return await GetState();
    }

    public async Task<IReadOnlyList<AutomationRank>> RankPhotos(bool keepOrder, int? top)
    {
        if (top is < 1) throw new InvalidOperationException("top must be 1 or more.");
        await OnUi(() =>
        {
            if (main.Files.Count == 0) throw new InvalidOperationException("No folder is open.");
            if (main.IsRanking) throw new InvalidOperationException("Ranking is already running.");
        });
        if (!await Dispatcher.UIThread.InvokeAsync(main.RankByQualityAsync))
            throw new InvalidOperationException("Ranking was cancelled.");
        return await OnUi(() =>
        {
            var ranked = main.Files
                .Select((file, i) => (File: file, Index: i + 1))
                .OrderByDescending(x => x.File.Quality?.Total ?? -1)
                .ThenBy(x => x.Index)
                .Take(top ?? int.MaxValue)
                .Select((x, i) => new AutomationRank(i + 1, x.Index, x.File.FileName, x.File.Quality?.Total, x.File.Quality?.Sharpness,
                    x.File.Quality?.Exposure, x.File.Quality?.Noise, x.File.Quality?.Iso, x.File.Quality?.HasFaces))
                .ToList();
            if (!keepOrder) main.SortByName();
            return (IReadOnlyList<AutomationRank>)ranked;
        });
    }

    public Task<AutomationAdjustments> GetAdjustments() => OnUi(() =>
    {
        RequirePhoto();
        return Snapshot();
    });

    private static readonly string[] HslChannels = ["hue", "saturation", "luminance"];
    private static readonly string[] ReplaceKeys = ["center", "width", "softness", "hue", "saturation", "luminance"];

    private static ColorMix ApplyHsl(ColorMix mix, IReadOnlyDictionary<string, double> hsl)
    {
        foreach (var (key, value) in hsl)
        {
            var parts = key.Split('_', 2);
            int channel = parts.Length == 2 ? Array.FindIndex(HslChannels, c => string.Equals(c, parts[0], StringComparison.OrdinalIgnoreCase)) : -1;
            int band = parts.Length == 2 ? ColorMix.BandNames.ToList().FindIndex(b => string.Equals(b, parts[1], StringComparison.OrdinalIgnoreCase)) : -1;
            if (channel < 0 || band < 0)
                throw new InvalidOperationException($"Unknown hsl key '{key}'. Use <hue|saturation|luminance>_<{string.Join("|", ColorMix.BandNames.Select(b => b.ToLowerInvariant()))}>, e.g. hue_orange.");
            if (!double.IsFinite(value)) throw new InvalidOperationException($"'{key}' must be a finite number.");
            mix = mix.WithBand(channel, band, (float)value);
        }
        return mix;
    }

    private static ColorMix ApplyCurves(ColorMix mix, IReadOnlyDictionary<string, List<List<double>>> curves)
    {
        foreach (var (key, points) in curves)
        {
            int index = Array.FindIndex(ColorMix.CurveNames.ToArray(), n => string.Equals(n, key, StringComparison.OrdinalIgnoreCase));
            if (index < 0) throw new InvalidOperationException($"Unknown curve '{key}'. Known: {string.Join(", ", ColorMix.CurveNames.Select(n => n.ToLowerInvariant()))}.");
            if (points.Count == 0) { mix = mix.WithCurve(index, [new(0, 0), new(255, 255)]); continue; }
            if (points.Count < 2 || points.Count > ColorMix.MaxPoints || points.Any(p => p.Count != 2 || !p.All(double.IsFinite)))
                throw new InvalidOperationException($"Curve '{key}' needs 2..{ColorMix.MaxPoints} points as [x, y] pairs in 0..255, or an empty list to straighten it.");
            mix = mix.WithCurve(index, points.Select(p => new CurvePoint((float)p[0], (float)p[1])).ToArray());
        }
        return mix;
    }

    private static readonly string[] GradeKeys = ["shadow_hue", "shadow_amount", "mid_hue", "mid_amount", "high_hue", "high_amount", "balance"];

    private static ColorGrade ApplyGrade(ColorGrade grade, IReadOnlyDictionary<string, double> values)
    {
        foreach (var (key, value) in values)
        {
            if (!GradeKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unknown grade key '{key}'. Known: {string.Join(", ", GradeKeys)}.");
            if (!double.IsFinite(value)) throw new InvalidOperationException($"'{key}' must be a finite number.");
            var v = (float)value;
            grade = key.ToLowerInvariant() switch
            {
                "shadow_hue" => grade with { ShadowHue = v },
                "shadow_amount" => grade with { ShadowAmount = v },
                "mid_hue" => grade with { MidHue = v },
                "mid_amount" => grade with { MidAmount = v },
                "high_hue" => grade with { HighHue = v },
                "high_amount" => grade with { HighAmount = v },
                _ => grade with { Balance = v },
            };
        }
        return grade;
    }

    private static ColorReplace ApplyReplace(ColorReplace replace, IReadOnlyDictionary<string, double> values)
    {
        foreach (var (key, value) in values)
        {
            if (!ReplaceKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unknown replace key '{key}'. Known: {string.Join(", ", ReplaceKeys)}.");
            if (!double.IsFinite(value)) throw new InvalidOperationException($"'{key}' must be a finite number.");
            var v = (float)value;
            replace = key.ToLowerInvariant() switch
            {
                "center" => replace with { Center = v },
                "width" => replace with { Width = v },
                "softness" => replace with { Softness = v },
                "hue" => replace with { Hue = v },
                "saturation" => replace with { Saturation = v },
                _ => replace with { Luminance = v },
            };
        }
        return replace;
    }

    public Task<AutomationAdjustments> SetAdjustments(IReadOnlyDictionary<string, double>? values, string? crop, int? rotateQuarters, bool reset,
        IReadOnlyDictionary<string, double>? hsl = null, IReadOnlyDictionary<string, double>? replace = null,
        IReadOnlyDictionary<string, List<List<double>>>? curves = null, IReadOnlyDictionary<string, double>? grade = null)
    {
        return OnUi(() =>
        {
            RequirePhoto();
            var adjust = Process.Adjust;
            var next = reset
                ? adjust.Value with
                {
                    Exposure = 0, Contrast = 0, Highlights = 0, Shadows = 0, Whites = 0, Blacks = 0, Saturation = 0, Vibrance = 0,
                    Temperature = 0, Tint = 0, Sharpness = 0, Clarity = 0, Texture = 0, Dehaze = 0, Defringe = 0, Vignette = 0, Grain = 0, Glow = 0, Halation = 0, NoiseLuma = 0, NoiseColor = 0,
                    Straighten = 0, Zoom = 1, PanX = 0, PanY = 0, Distortion = 0, KeystoneV = 0, KeystoneH = 0,
                    AiDenoise = 0, SkinSmoothing = 0, BackgroundBlur = 0, BackgroundLight = 0, BackgroundSaturation = 0, Mix = null, Replace = null, Grade = null,
                }
                : adjust.Value;
            if (hsl is { Count: > 0 }) next = next with { Mix = ApplyHsl(next.Mix ?? new ColorMix(), hsl) };
            if (curves is { Count: > 0 }) next = next with { Mix = ApplyCurves(next.Mix ?? new ColorMix(), curves) };
            if (replace is { Count: > 0 }) next = next with { Replace = ApplyReplace(next.Replace ?? new ColorReplace(), replace) };
            if (grade is { Count: > 0 }) next = next with { Grade = ApplyGrade(next.Grade ?? new ColorGrade(), grade) };
            if (rotateQuarters is { } q) next = next with { Quarter = ((q % 4) + 4) % 4, PanX = 0, PanY = 0 };
            if (crop != null)
            {
                var choice = PhotoAdjust.CropChoices.FirstOrDefault(c => string.Equals(c.Label, crop, StringComparison.OrdinalIgnoreCase));
                if (choice.Label == null) throw new InvalidOperationException($"Unknown crop '{crop}'. Known: {string.Join(", ", PhotoAdjust.CropChoices.Select(c => c.Label))}.");
                next = next with { Aspect = choice.Ratio };
            }
            if (values != null)
                foreach (var (key, value) in values)
                {
                    var knob = Knobs.FirstOrDefault(k => string.Equals(k.Name, key, StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidOperationException($"Unknown adjustment '{key}'. Known: {string.Join(", ", AdjustmentNames)}.");
                    if (!double.IsFinite(value)) throw new InvalidOperationException($"'{key}' must be a finite number.");
                    double set = Math.Clamp(value, knob.Min, knob.Max);
                    if (knob.Name == "ai_denoise")
                    {
                        if (set > 0 && AiDenoiser.Current?.State == AiDenoiseState.Unavailable)
                            throw new InvalidOperationException("AI denoise is not available on this computer; use noise_luma and noise_color.");
                        set = Math.Min(set, MaxSuggestedAiDenoise);
                    }
                    next = knob.Set(next, (float)set);
                }
            adjust.Apply(next.Normalized(), geometry: crop != null || rotateQuarters != null || values?.Keys.Any(k => k is "straighten" or "zoom" or "pan_x" or "pan_y" or "distortion" or "keystone_v" or "keystone_h") == true);
            return Snapshot();
        });
    }

    public async Task<AutomationAdjustments> AutoStraighten()
    {
        await OnUi(RequirePhoto);
        var done = await Dispatcher.UIThread.InvokeAsync(Process.TryAutoStraighten);
        return await OnUi(() => done ? Snapshot() : throw new InvalidOperationException(Process.StraightenStatus));
    }

    private AutomationAdjustments Snapshot()
    {
        var a = Process.Adjust.Value.Normalized();
        var crop = PhotoAdjust.CropChoices.FirstOrDefault(c => c.Ratio == a.Aspect).Label ?? "Original";
        var hsl = new Dictionary<string, double>();
        var curves = new Dictionary<string, IReadOnlyList<double[]>>();
        if (a.Mix is { } mix)
        {
            for (int c = 0; c < HslChannels.Length; c++)
                for (int b = 0; b < ColorMix.Bands; b++)
                    if (mix.Band(c, b) != 0f) hsl[$"{HslChannels[c]}_{ColorMix.BandNames[b].ToLowerInvariant()}"] = Math.Round((double)mix.Band(c, b), 2);
            for (int i = 0; i < ColorMix.CurveNames.Count; i++)
                if (!ColorMix.IsStraight(mix.Curve(i)))
                    curves[ColorMix.CurveNames[i].ToLowerInvariant()] = mix.Curve(i).Select(p => new[] { Math.Round((double)p.X, 1), Math.Round((double)p.Y, 1) }).ToList();
        }
        var replace = a.Replace is { } r
            ? new Dictionary<string, double>
            {
                ["center"] = Math.Round(r.Center, 1), ["width"] = Math.Round(r.Width, 1), ["softness"] = Math.Round(r.Softness, 1),
                ["hue"] = Math.Round(r.Hue, 1), ["saturation"] = Math.Round(r.Saturation, 1), ["luminance"] = Math.Round(r.Luminance, 1),
            }
            : null;
        var grade = a.Grade is { } g
            ? new Dictionary<string, double>
            {
                ["shadow_hue"] = Math.Round(g.ShadowHue, 1), ["shadow_amount"] = Math.Round(g.ShadowAmount, 1),
                ["mid_hue"] = Math.Round(g.MidHue, 1), ["mid_amount"] = Math.Round(g.MidAmount, 1),
                ["high_hue"] = Math.Round(g.HighHue, 1), ["high_amount"] = Math.Round(g.HighAmount, 1), ["balance"] = Math.Round(g.Balance, 1),
            }
            : null;
        return new(Knobs.ToDictionary(k => k.Name, k => Math.Round((double)k.Get(a), 2)), crop,
            PhotoAdjust.CropChoices.Select(c => c.Label).ToList(), hsl, replace, curves, grade);
    }

    private sealed record LocalKnob(string Name, double Min, double Max, Func<LocalAdjust, float> Get, Action<MasksViewModel, double> Set);

    private static readonly LocalKnob[] LocalKnobs =
    [
        new("exposure", -PhotoAdjust.MaxExposure, PhotoAdjust.MaxExposure, a => a.Exposure, (m, v) => m.Exposure = v),
        new("contrast", -100, 100, a => a.Contrast, (m, v) => m.Contrast = v),
        new("highlights", -100, 100, a => a.Highlights, (m, v) => m.Highlights = v),
        new("shadows", -100, 100, a => a.Shadows, (m, v) => m.Shadows = v),
        new("whites", -100, 100, a => a.Whites, (m, v) => m.Whites = v),
        new("blacks", -100, 100, a => a.Blacks, (m, v) => m.Blacks = v),
        new("temperature", -100, 100, a => a.Temperature, (m, v) => m.Temperature = v),
        new("tint", -100, 100, a => a.Tint, (m, v) => m.Tint = v),
        new("saturation", -100, 100, a => a.Saturation, (m, v) => m.Saturation = v),
        new("vibrance", -100, 100, a => a.Vibrance, (m, v) => m.Vibrance = v),
        new("sharpness", 0, 100, a => a.Sharpness, (m, v) => m.Sharpness = v),
        new("clarity", -100, 100, a => a.Clarity, (m, v) => m.Clarity = v),
    ];

    private static readonly Dictionary<string, MaskKind> MaskKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["person"] = MaskKind.Person, ["skin"] = MaskKind.Skin, ["subject"] = MaskKind.Subject,
        ["area"] = MaskKind.Area, ["radial"] = MaskKind.Radial, ["linear"] = MaskKind.Linear,
    };

    public static IReadOnlyList<string> MaskKindNames { get; } = MaskKinds.Keys.ToList();

    public async Task<IReadOnlyList<AutomationMask>> ListMasks()
    {
        await Settle();
        return await OnUi(MaskList);
    }

    public async Task<IReadOnlyList<AutomationMask>> AddMask(string kind, IReadOnlyDictionary<string, double>? values, double? amount, bool invert,
        IReadOnlyDictionary<string, double>? shape = null, double? softness = null)
    {
        await OnUi(() =>
        {
            RequirePhoto();
            if (!MaskKinds.TryGetValue(kind, out var k))
                throw new InvalidOperationException($"Unknown mask kind '{kind}'. Known: {string.Join(", ", MaskKindNames)}.");
            var masks = Process.Masks;
            if (!masks.CanAddMask) throw new InvalidOperationException($"At most {MaskSet.MaxMasks} masks per photo.");
            if (!MasksViewModel.IsAvailable(k)) throw new InvalidOperationException($"The '{kind}' mask needs an AI model that is not available on this computer.");
            masks.AddMask(k);
            ApplyMask(masks, values, amount, invert: invert ? true : null, enabled: null, shape, softness);
        });
        await Settle();
        return await OnUi(MaskList);
    }

    public async Task<IReadOnlyList<AutomationMask>> SetMask(string mask, IReadOnlyDictionary<string, double>? values, double? amount, bool? enabled, bool? invert,
        IReadOnlyDictionary<string, double>? shape = null, double? softness = null)
    {
        await OnUi(() =>
        {
            RequirePhoto();
            var masks = Process.Masks;
            var row = FindMask(masks, mask);
            masks.SelectCommand.Execute(row);
            ApplyMask(masks, values, amount, invert, enabled, shape, softness);
        });
        await Settle();
        return await OnUi(MaskList);
    }

    public async Task<IReadOnlyList<AutomationMask>> RemoveMask(string mask)
    {
        await OnUi(() =>
        {
            RequirePhoto();
            var masks = Process.Masks;
            masks.DeleteCommand.Execute(FindMask(masks, mask));
        });
        return await OnUi(MaskList);
    }

    private const double EdgeTouch = 0.004;

    private (double L, double T, double R, double B)? BoxOf(PhotoMask mask)
    {
        if (Process.PlaneOf(mask) is not { } found) return null;
        var (plane, w, h) = found;
        int left = w, top = h, right = -1, bottom = -1;
        if (!plane.IsEmpty)
            for (int y = plane.Bounds.Top; y < plane.Bounds.Bottom; y++)
            {
                var row = plane.Row(y);
                for (int i = 0; i < row.Length; i++)
                {
                    if (row[i] < 128) continue;
                    int x = plane.Bounds.X + i;
                    if (x < left) left = x;
                    if (x > right) right = x;
                    if (y < top) top = y;
                    if (y > bottom) bottom = y;
                }
            }
        return right < 0 ? null : ((double)left / w, (double)top / h, (double)(right + 1) / w, (double)(bottom + 1) / h);
    }

    private async Task<(double L, double T, double R, double B)> BoxOfMask(string mask)
    {
        await Settle();
        return await OnUi(() =>
        {
            var item = MaskItem(mask);
            if (Process.PlaneOf(item) is null) throw new InvalidOperationException("The mask is not ready yet; try again in a moment.");
            return BoxOf(item) ?? throw new InvalidOperationException("The mask selects nothing in the visible picture.");
        });
    }

    public async Task<AutomationFraming> FrameMask(string mask, double margin, double? centerX = null, double? centerY = null)
    {
        await OnUi(() =>
        {
            RequirePhoto();
            var adjust = Process.Adjust;
            adjust.Apply((adjust.Value with { Zoom = 1, PanX = 0, PanY = 0 }).Normalized(), geometry: true);
        });
        var box = await BoxOfMask(mask);
        await OnUi(() =>
        {
            double m = Math.Clamp(margin, 0, 1);
            double bw = Math.Min(1, (box.R - box.L) * (1 + 2 * m)), bh = Math.Min(1, (box.B - box.T) * (1 + 2 * m));
            double zoom = Math.Clamp(1 / Math.Max(bw, bh), 1, PhotoAdjust.MaxZoom);
            double cx = Math.Clamp(centerX ?? (box.L + box.R) / 2, 0, 1), cy = Math.Clamp(centerY ?? (box.T + box.B) / 2, 0, 1);
            var adjust = Process.Adjust;
            adjust.Apply((adjust.Value with { Zoom = (float)zoom, PanX = (float)((cx - 0.5) * zoom), PanY = (float)((cy - 0.5) * zoom) }).Normalized(), geometry: true);
        });
        var after = await BoxOfMask(mask);
        var cut = new List<string>();
        if (after.L <= EdgeTouch) cut.Add("left");
        if (after.T <= EdgeTouch) cut.Add("top");
        if (after.R >= 1 - EdgeTouch) cut.Add("right");
        if (after.B >= 1 - EdgeTouch) cut.Add("bottom");
        var adjustments = await OnUi(Snapshot);
        return new AutomationFraming(adjustments,
            new Dictionary<string, double> { ["left"] = Math.Round(after.L, 3), ["top"] = Math.Round(after.T, 3), ["right"] = Math.Round(after.R, 3), ["bottom"] = Math.Round(after.B, 3) },
            cut.Count == 0,
            cut.Count == 0 ? null : $"The subject touches the {string.Join(" and ", cut)} edge: the original frame ends there (or the crop leaves no room to move that way), so it stays cut. Try another crop ratio or pick another photo.");
    }

    private PhotoMask MaskItem(string mask)
    {
        var masks = Process.Masks;
        var row = FindMask(masks, mask);
        return masks.Value!.Items.First(m => m.Id == row.Id);
    }

    private IReadOnlyDictionary<string, double>? Describe(PhotoMask mask)
    {
        var (map, scale) = Process.CropCentre();
        return mask.Components.Count == 0 ? null : MaskShapes.Describe(mask.Components[0], map, scale);
    }

    private double? CoverageOf(PhotoMask mask)
    {
        if (Process.PlaneOf(mask) is not { } found) return null;
        var (plane, w, h) = found;
        if (plane.IsEmpty) return 0;
        long sum = 0;
        for (int y = plane.Bounds.Top; y < plane.Bounds.Bottom; y++)
            foreach (var a in plane.Row(y)) sum += a;
        return Math.Round(sum / 255.0 / Math.Max(1, (long)w * h) * 100, 1);
    }

    private static MaskRow FindMask(MasksViewModel masks, string mask)
    {
        if (int.TryParse(mask, out var index) && index >= 1 && index <= masks.Rows.Count) return masks.Rows[index - 1];
        return masks.Rows.FirstOrDefault(r => string.Equals(r.Title, mask, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Mask '{mask}' not found. Use list_masks; index is 1-based.");
    }

    private void ApplyMask(MasksViewModel masks, IReadOnlyDictionary<string, double>? values, double? amount, bool? invert, bool? enabled,
        IReadOnlyDictionary<string, double>? shape = null, double? softness = null)
    {
        if (values != null)
            foreach (var (key, value) in values)
            {
                var knob = LocalKnobs.FirstOrDefault(k => string.Equals(k.Name, key, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"Unknown mask adjustment '{key}'. Known: {string.Join(", ", LocalKnobs.Select(k => k.Name))}.");
                if (!double.IsFinite(value)) throw new InvalidOperationException($"'{key}' must be a finite number.");
                knob.Set(masks, Math.Clamp(value, knob.Min, knob.Max));
            }
        if (shape is { Count: > 0 })
        {
            var given = MaskShapes.Checked(masks.SelectedComponent, shape);
            var (map, scale) = Process.CropCentre();
            masks.EditShape(c => MaskShapes.Moved(c, given, map, scale));
        }
        if (softness is { } soft) masks.Softness = Math.Clamp(soft, 0, 100);
        if (amount is { } a) masks.Amount = Math.Clamp(a, 0, 100);
        if (invert is { } i) masks.InvertMask = i;
        if (enabled is { } e && masks.Selected is { } m && m.Enabled != e)
            masks.ToggleEnabledCommand.Execute(masks.Rows.First(r => r.Id == m.Id));
    }

    private IReadOnlyList<AutomationMask> MaskList()
    {
        var masks = Process.Masks;
        var items = masks.Value?.Items ?? [];
        return items.Select((m, i) => new AutomationMask(
            i + 1, m.Name, m.Enabled, m.Invert, Math.Round(m.Amount * 100),
            LocalKnobs.Where(k => k.Get(m.Adjust) != 0f).ToDictionary(k => k.Name, k => Math.Round((double)k.Get(m.Adjust), 2)),
            m.Components.Any(c => Process.StatusOf(c) is AiStatus.Unavailable or AiStatus.NotFound)
                ? "AI model unavailable for this mask"
                : null, Describe(m), CoverageOf(m), Math.Round(m.Softness),
            BoxOf(m) is { } b
                ? new Dictionary<string, double> { ["left"] = Math.Round(b.L, 3), ["top"] = Math.Round(b.T, 3), ["right"] = Math.Round(b.R, 3), ["bottom"] = Math.Round(b.B, 3),
                    ["center_x"] = Math.Round((b.L + b.R) / 2, 3), ["center_y"] = Math.Round((b.T + b.B) / 2, 3) }
                : null)).ToList();
    }

    public Task<IReadOnlyList<AutomationLook>> ListLooks() => OnUi<IReadOnlyList<AutomationLook>>(() =>
    {
        RequirePhoto();
        return Process.Items.Select(i => new AutomationLook(i.Entry.Id, i.Name, i.Entry.Kind.ToString(), i.Detail, i.IsActive)).ToList();
    });

    public Task<AutomationState> ApplyLook(string look, double? strength) => OnUi(() =>
    {
        RequirePhoto();
        var matches = Process.Items.Where(i => i.Entry.Id == look).ToList();
        if (matches.Count == 0) matches = Process.Items.Where(i => string.Equals(i.Name, look, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) throw new InvalidOperationException($"Look '{look}' not found. Use list_looks.");
        if (matches.Count > 1) throw new InvalidOperationException($"'{look}' is ambiguous; pass the id from list_looks.");
        var item = matches[0];
        if (!item.IsActive) Process.UseItemCommand.Execute(item);
        if (!item.IsActive) throw new InvalidOperationException(Process.ImportStatus is { Length: > 0 } s ? s : $"Look '{look}' could not be applied.");
        if (strength is { } v) Process.Amount = v;
        return State();
    });

    public Task<AutomationState> ClearLook() => OnUi(() =>
    {
        RequirePhoto();
        Process.ClearLookCommand.Execute(null);
        return State();
    });

    public Task<AutomationState> Undo() => OnUi(() =>
    {
        RequirePhoto();
        if (Process.UndoCommand.CanExecute(null)) Process.UndoCommand.Execute(null);
        return State();
    });

    public Task<AutomationState> ResetAll() => OnUi(() =>
    {
        RequirePhoto();
        Process.ResetAll();
        return State();
    });

    public Task<AutomationState> Redo() => OnUi(() =>
    {
        RequirePhoto();
        if (Process.RedoCommand.CanExecute(null)) Process.RedoCommand.Execute(null);
        return State();
    });

    public static IReadOnlyList<string> ExportSizeNames { get; } = ["original", "half", "square", "instagram", "story", "landscape"];

    private static (PhSpectre.Rendering.ExportPreset Preset, bool Half) ExportSize(string? size) => size?.Trim().ToLowerInvariant() switch
    {
        null or "" or "original" => (PhSpectre.Rendering.ExportPreset.Original, false),
        "half" => (PhSpectre.Rendering.ExportPreset.Original, true),
        "square" => (PhSpectre.Rendering.ExportPreset.Square, false),
        "instagram" => (PhSpectre.Rendering.ExportPreset.InstagramPost, false),
        "story" => (PhSpectre.Rendering.ExportPreset.Story, false),
        "landscape" => (PhSpectre.Rendering.ExportPreset.TelegramLandscape, false),
        _ => throw new InvalidOperationException($"Unknown size '{size}'. Known: {string.Join(", ", ExportSizeNames)}."),
    };

    public async Task<string> Export(string? path, string? size = null, int? quality = null)
    {
        var (preset, half) = ExportSize(size);
        var target = await OnUi(() =>
        {
            RequirePhoto();
            if (Process.IsExporting) throw new InvalidOperationException("An export is already running.");
            if (!string.IsNullOrWhiteSpace(path)) return Path.GetFullPath(path);
            return PhSpectre.Services.SafeFiles.Unused(Process.DefaultExportDir, Process.SuggestedExportName, new HashSet<string>(), avoidExisting: true);
        });
        var directory = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        await OnUiAsync(() => Process.ExportAsync(target, null, (preset, half, quality is { } q ? Math.Clamp(q, 1, 100) : null)));
        if (!File.Exists(target))
            throw new InvalidOperationException(await OnUi(() => Process.ExportStatus is { Length: > 0 } s ? s : "Export failed."));
        return target;
    }

    private async Task<byte[]?> MaskAlpha(string? mask, int width, int height)
    {
        if (mask == null) return null;
        return await OnUi(() =>
        {
            if (Process.PlaneOf(MaskItem(mask)) is not { } found) throw new InvalidOperationException("The mask is not ready yet; try again in a moment.");
            if (found.Width != width || found.Height != height) throw new InvalidOperationException("The preview changed while the mask was drawn; try again.");
            return AutomationImages.AlphaOf(found.Plane, width, height);
        });
    }

    private async Task<(Image<Rgb24> Image, byte[]? Alpha)> Shown(bool original, string? mask)
    {
        await Settle();
        var png = await OnUi(() => Encode(original ? Process.Original : Process.Graded ?? Process.Original));
        var image = Image.Load<Rgb24>(png);
        try { return (image, await MaskAlpha(mask, image.Width, image.Height)); }
        catch { image.Dispose(); throw; }
    }

    public async Task<(byte[] Bytes, string MimeType)> Preview(int maxSide, bool jpeg, string? mask)
    {
        var (image, alpha) = await Shown(false, mask);
        using (image)
            return await Task.Run(() =>
            {
                if (alpha != null) AutomationImages.TintMask(image, alpha);
                return AutomationImages.Encode(image, maxSide, jpeg);
            });
    }

    public async Task<AutomationHistogram> Histogram(bool original, string? mask = null, IReadOnlyDictionary<string, double>? region = null)
    {
        if (original && (mask != null || region is { Count: > 0 }))
            throw new InvalidOperationException("A mask or region is measured on the edited result, not on the original.");
        if (mask != null && region is { Count: > 0 }) throw new InvalidOperationException("Pass either a mask or a region, not both.");
        var (image, alpha) = await Shown(original, mask);
        using (image)
            return await Task.Run(() =>
            {
                var h = ImageHistogram.Compute(image, AutomationImages.RegionOf(region, image.Width, image.Height), alpha);
                if (h.Total == 0) throw new InvalidOperationException("Nothing to measure: the mask covers nothing in the current frame.");
                double Mean(IReadOnlyList<int> bins) => Math.Round(Enumerable.Range(0, 256).Sum(i => (double)i * bins[i]) / Math.Max(1, h.Total) / 255 * 100, 1);
                var bins = new double[16];
                for (int i = 0; i < 256; i++) bins[i / 16] += h.Luma[i];
                string of = original ? "original" : mask != null ? $"result inside mask {mask}" : region is { Count: > 0 } ? "result inside region" : "result";
                return new AutomationHistogram(
                    of, Mean(h.Luma),
                    new[] { 1, 5, 25, 50, 75, 95, 99 }.ToDictionary(p => "p" + p, p => Math.Round(h.Percentile(p / 100.0) * 100, 1)),
                    Math.Round(h.ShadowClipping * 100, 2), Math.Round(h.HighlightClipping * 100, 2),
                    bins.Select(b => Math.Round(b / Math.Max(1, h.Total) * 100, 1)).ToList(),
                    new Dictionary<string, double> { ["r"] = Mean(h.Red), ["g"] = Mean(h.Green), ["b"] = Mean(h.Blue) });
            });
    }

    private async Task Settle()
    {
        await OnUi(RequirePhoto);
        await Task.Delay(SettleDelay);
        var until = DateTime.UtcNow + LoadTimeout;
        while (DateTime.UtcNow < until && await OnUi(() => Process.IsRendering || Process.IsPreparingMasks)) await Task.Delay(PollInterval);
    }

    private static byte[] Encode(global::Avalonia.Media.Imaging.Bitmap? bitmap)
    {
        if (bitmap == null) throw new InvalidOperationException("Nothing to show yet.");
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return stream.ToArray();
    }

    private void EnsureEditing()
    {
        if (Settings.IsCameraMode) throw new InvalidOperationException("Switch the app out of camera mode first.");
        if (!Settings.IsEditMode) throw new InvalidOperationException("Switch the app to the photo editor (not collage) first.");
        if (Settings.EditTab != 0) Settings.EditTab = 0;
        if (Process.LookIsCrop) Process.LookSection = 0;
    }

    private void RequirePhoto()
    {
        EnsureEditing();
        if (!Process.HasPhoto) throw new InvalidOperationException(Process.HasError ? Process.ErrorText : "No photo is open. Use open_folder or select_photo.");
        if (!Process.Items.Any()) Process.Refresh();
    }

    private async Task WaitForPhoto()
    {
        var until = DateTime.UtcNow + LoadTimeout;
        while (DateTime.UtcNow < until)
        {
            var ready = await OnUi(() => main.SelectedFile == null
                || Process.HasError
                || (Process.HasPhoto && Process.PhotoName == main.SelectedFile.FileName));
            if (ready) return;
            await Task.Delay(PollInterval);
        }
    }
}
