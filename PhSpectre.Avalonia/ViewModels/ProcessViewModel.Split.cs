using System;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    private bool _splitView;
    private double _splitPos = 0.5;

    public bool SplitView
    {
        get => _splitView;
        set
        {
            if (_splitView == value) return;
            _splitView = value;
            OnPropertyChanged(); OnPropertyChanged(nameof(CompareIndex)); RaiseSplit();
        }
    }

    public double SplitPos
    {
        get => _splitPos;
        set
        {
            value = Math.Clamp(value, 0.02, 0.98);
            if (_splitPos == value) return;
            _splitPos = value;
            ViewChanged?.Invoke();
        }
    }

    public bool CanSplit => HasPhoto && ShowPhotoView && Graded != null && Original != null && !ShowOriginal && !NeedsTiles
        && CurrentAdjustSettings().WithoutTone().WithoutCleaning().IsNoOp && PictureOf(true) == PictureOf(false);

    public bool SplitActive => SplitView && CanSplit;

    public bool ShowSplitHint => HasPhoto && SplitView && !ShowOriginal && Graded != null && !CanSplit;

    private void RaiseSplit()
    {
        OnPropertyChanged(nameof(SplitActive)); OnPropertyChanged(nameof(ShowSplitHint));
        ViewChanged?.Invoke();
    }
}
