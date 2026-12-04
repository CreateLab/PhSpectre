using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    [ObservableProperty] private HueSpectrum? _spectrum;

    private void ResetSpectrum()
    {
        Spectrum = null;
        _ = MeasureSpectrum();
    }

    private async Task MeasureSpectrum()
    {
        var src = _source;
        if (src == null) return;
        var copy = src.Clone();
        var measured = await Task.Run(() => { using (copy) return HueSpectrum.Compute(copy); });
        if (ReferenceEquals(src, _source)) Spectrum = measured;
    }
}
