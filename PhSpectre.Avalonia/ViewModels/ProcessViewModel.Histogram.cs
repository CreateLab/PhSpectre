using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    [ObservableProperty] private bool _showHistogram;
    private ImageHistogram? _originalHistogram, _resultHistogram;

    public ImageHistogram? Histogram => ShowOriginal || Graded == null ? _originalHistogram : _resultHistogram;
    public bool ShowHistogramPanel => ShowHistogram && HasPhoto && !LookIsCrop && Histogram != null;
    public double HistogramWidth => PhoneStage ? 140 : 220;
    public double HistogramHeight => PhoneStage ? 70 : 110;

    private void RaiseHistogram()
    {
        OnPropertyChanged(nameof(Histogram)); OnPropertyChanged(nameof(ShowHistogramPanel));
    }

    partial void OnShowHistogramChanged(bool value)
    {
        RaiseHistogram();
        if (!value) return;
        _ = MeasureOriginal();
        ScheduleRender();
    }

    private void ResetHistogram()
    {
        _originalHistogram = _resultHistogram = null;
        RaiseHistogram();
        if (ShowHistogram) _ = MeasureOriginal();
    }

    private async Task MeasureOriginal()
    {
        var src = _source;
        if (src == null || _originalHistogram != null) return;
        var copy = src.Clone();
        var measured = await Task.Run(() => { using (copy) return ImageHistogram.Compute(copy); });
        if (!ReferenceEquals(src, _source)) return;
        _originalHistogram = measured;
        RaiseHistogram();
    }

    [RelayCommand]
    private async Task AutoLight()
    {
        var src = _source;
        if (src == null) return;
        var geometry = CurrentAdjustSettings().WithoutTone().WithoutCleaning() with { Points = Adjust.Value.Points };
        var copy = src.Clone();
        var auto = await Task.Run(() =>
        {
            using (copy)
            {
                using var framed = geometry.Render(copy);
                return AutoTone.Suggest(ImageHistogram.Compute(framed));
            }
        });
        if (!ReferenceEquals(src, _source)) return;
        CommitNow();
        Adjust.Apply(Adjust.Value with
        {
            Exposure = auto.Exposure, Contrast = auto.Contrast, Highlights = auto.Highlights,
            Shadows = auto.Shadows, Whites = auto.Whites, Blacks = auto.Blacks,
        });
    }
}
