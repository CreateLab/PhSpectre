using System;
using System.Threading.Tasks;
using PhSpectre.ColorGrading;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    public bool ShowAiDenoise => AiDenoiser.Current?.State == AiDenoiseState.Available;

    private async Task CheckAiDenoiseAsync()
    {
        if (AiDenoiser.Current is not { State: AiDenoiseState.Unknown } denoiser) return;
        try { await Task.Run(denoiser.Check); }
        catch (Exception ex) { Services.AppLogger.LogError("AI denoise check failed", ex); }
        OnPropertyChanged(nameof(ShowAiDenoise));
    }

    private static float AiStrength(PhotoAdjust? adjust, GradeStack look) =>
        Math.Max(adjust?.Normalized().AiDenoise ?? 0f, look.AiDenoise);
}
