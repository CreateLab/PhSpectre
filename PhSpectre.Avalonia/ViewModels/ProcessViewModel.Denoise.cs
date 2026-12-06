using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.ColorGrading;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    [ObservableProperty] private bool _askSlowAiDenoise;
    [ObservableProperty] private bool _checkingSlowAiDenoise;

    public bool ShowAiDenoise => AiDenoiser.Current?.State == AiDenoiseState.Available;

    public bool ShowSlowAiDenoise => AiDenoiser.Fallback is { } fallback && AiDenoiser.Current is { State: AiDenoiseState.Unavailable } current
                                     && !ReferenceEquals(current, fallback.Denoiser);

    internal async Task CheckAiDenoiseAsync()
    {
        if (AiDenoiser.Current is not { State: AiDenoiseState.Unknown } denoiser) return;
        try
        {
            await Task.Run(denoiser.Check);
            if (denoiser.State == AiDenoiseState.Unavailable && AiDenoiser.Fallback is { Accepted: true } fallback)
                await UseSlowAiDenoiseAsync(fallback);
        }
        catch (Exception ex) { Services.AppLogger.LogError("AI denoise check failed", ex); }
        NotifyAiDenoise();
    }

    private static async Task UseSlowAiDenoiseAsync(AiDenoiseFallback fallback)
    {
        AiDenoiser.Current = fallback.Denoiser;
        await Task.Run(fallback.Denoiser.Check);
    }

    private void NotifyAiDenoise()
    {
        OnPropertyChanged(nameof(ShowAiDenoise));
        OnPropertyChanged(nameof(ShowSlowAiDenoise));
    }

    [RelayCommand]
    private void AskSlowDenoise() => AskSlowAiDenoise = true;

    [RelayCommand]
    private void CancelSlowDenoise() => AskSlowAiDenoise = false;

    [RelayCommand]
    private async Task AcceptSlowDenoise()
    {
        if (AiDenoiser.Fallback is not { } fallback) return;
        CheckingSlowAiDenoise = true;
        try
        {
            fallback.Accept();
            await UseSlowAiDenoiseAsync(fallback);
        }
        catch (Exception ex) { Services.AppLogger.LogError("AI denoise (CPU) check failed", ex); }
        finally
        {
            CheckingSlowAiDenoise = false;
            AskSlowAiDenoise = false;
            NotifyAiDenoise();
        }
        if (ShowAiDenoise) Adjust.EnableAiDenoiseCommand.Execute(null);
    }

    private static float AiStrength(PhotoAdjust? adjust, GradeStack look) =>
        Math.Max(adjust?.Normalized().AiDenoise ?? 0f, look.AiDenoise);
}
