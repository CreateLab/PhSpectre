using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.Services;

public sealed record AutomationCrop(string Ratio, double Zoom, IReadOnlyDictionary<string, double> Kept);

public sealed partial class AppAutomation
{
    public Task<AutomationCrop> CropTo(double left, double top, double right, double bottom, string? ratio) => OnUi(() =>
    {
        RequirePhoto();
        if (!new[] { left, top, right, bottom }.All(double.IsFinite) || right - left < 0.05 || bottom - top < 0.05
            || left < 0 || top < 0 || right > 1 || bottom > 1)
            throw new InvalidOperationException("left < right and top < bottom, all 0..1 of the uncropped photo.");
        if (ratio != null && !PhotoAdjust.CropChoices.Any(c => string.Equals(c.Label, ratio, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Unknown ratio '{ratio}'. Known: {string.Join(", ", PhotoAdjust.CropChoices.Select(c => c.Label))}.");
        var (width, height) = Process.PreviewSize;
        var next = Process.Adjust.Value.Keeping(width, height, left, top, right, bottom, ratio);
        Process.Adjust.Apply(next, geometry: true);
        var kept = next.KeptArea(width, height);
        return new AutomationCrop(
            PhotoAdjust.CropChoices.First(c => c.Ratio == next.Aspect).Label, Math.Round((double)next.Zoom, 2),
            new Dictionary<string, double>
            {
                ["left"] = Math.Round(kept.Left, 3), ["top"] = Math.Round(kept.Top, 3),
                ["right"] = Math.Round(kept.Right, 3), ["bottom"] = Math.Round(kept.Bottom, 3),
            });
    });
}
