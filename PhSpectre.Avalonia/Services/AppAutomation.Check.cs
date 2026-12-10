using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Avalonia.Services;

public sealed record AutomationCheck(
    double MedianBrightness, double HighlightClippingPercent, double NearWhitePercent, double ShadowClippingPercent,
    IReadOnlyDictionary<string, double>? Skin, string? SkinVerdict, IReadOnlyList<string> Problems);

public sealed record AutomationSkinMatch(double Before, double After, double Target, double Exposure, double Highlights, string? Note);

public sealed partial class AppAutomation
{
    private const double MaxSkinShift = 1.2, SkinTolerance = 1.5, ScreenGamma = 2.2, HighlightStep = 25, MinHighlights = -80;

    public async Task<AutomationSkinMatch> MatchSkin(double target)
    {
        if (!double.IsFinite(target) || target is < 30 or > 80) throw new InvalidOperationException("target is a skin brightness of 30..80.");
        var first = await Check();
        if (first.Skin == null) throw new InvalidOperationException("No face was found, so nothing was changed. Set the exposure by hand.");
        var (start, highlights) = await OnUi(() => ((double)Process.Adjust.Value.Exposure, (double)Process.Adjust.Value.Highlights));
        double exposure = start, before = first.Skin["brightness"], now = before;
        double allowedClipping = Math.Max(1, first.HighlightClippingPercent);
        string? note = null;
        for (int step = 0; step < 6 && Math.Abs(now - target) > SkinTolerance; step++)
        {
            double wanted = exposure + ScreenGamma * Math.Log2(target / now);
            double next = Math.Round(Math.Clamp(wanted, start - MaxSkinShift, start + MaxSkinShift), 2);
            if (next == exposure) break;
            await SetLight(next, highlights);
            var check = await Check();
            if (next > exposure && check.HighlightClippingPercent > allowedClipping)
            {
                if (highlights <= MinHighlights)
                {
                    await SetLight(exposure, highlights);
                    note = "Stopped before the highlights blew out. Brighten only a face mask for the rest.";
                    break;
                }
                highlights = Math.Max(MinHighlights, highlights - HighlightStep);
                await SetLight(exposure, highlights);
                now = (await Check()).Skin?["brightness"] ?? now;
                continue;
            }
            exposure = next;
            now = check.Skin?["brightness"] ?? now;
        }
        if (note == null && Math.Abs(now - target) > SkinTolerance + 2)
            note = FormattableString.Invariant($"Stopped at the limit of {MaxSkinShift} EV from where the exposure was.");
        return new AutomationSkinMatch(before, now, target, exposure, highlights, note);
    }

    private Task SetLight(double exposure, double highlights) =>
        SetAdjustments(new Dictionary<string, double> { ["exposure"] = exposure, ["highlights"] = highlights }, null, null, false, null, null, null, null);

    public async Task<AutomationCheck> Check()
    {
        var (image, _) = await Shown(false, null);
        using (image)
            return await Task.Run(() => CheckOf(image));
    }

    private static AutomationCheck CheckOf(Image<Rgb24> image)
    {
        var r = PhotoCheck.Run(image);
        return new AutomationCheck(
            Math.Round(r.MedianBrightness * 100, 1), Math.Round(r.HighlightClipping * 100, 2),
            Math.Round(r.NearWhite * 100, 2), Math.Round(r.ShadowClipping * 100, 2),
            r.Skin is { } s
                ? new Dictionary<string, double>
                {
                    ["brightness"] = Math.Round(s.Brightness * 100, 1), ["hue"] = Math.Round(s.Hue, 1),
                    ["saturation"] = Math.Round(s.Saturation * 100, 1),
                }
                : null,
            r.Skin?.Verdict, r.Problems);
    }
}
