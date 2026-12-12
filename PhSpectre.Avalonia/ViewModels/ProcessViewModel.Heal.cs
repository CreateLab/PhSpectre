using System;
using CommunityToolkit.Mvvm.ComponentModel;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    private bool _spotTool;
    [ObservableProperty] private double _spotSize = 0.6;
    [ObservableProperty] private int _spotModeIndex;

    public bool SpotTool
    {
        get => _spotTool;
        set
        {
            if (_spotTool == value) return;
            _spotTool = value;
            if (value) StopPicking();
            OnPropertyChanged(); OnPropertyChanged(nameof(SpotToolShown));
            ViewChanged?.Invoke();
        }
    }

    public bool SpotToolShown => HasPhoto && LookIsPortrait && SpotTool && !ShowOriginal && !PanHeld;

    public string SpotSizeText => $"{SpotSize:0.0}%";

    partial void OnSpotSizeChanged(double value) { OnPropertyChanged(nameof(SpotSizeText)); ViewChanged?.Invoke(); }

    public void AddSpotAt(double screenX, double screenY)
    {
        if (!SpotToolShown || _source is not { } src || ScreenMapping() is not { } map) return;
        var (cu, cv) = map.ToSource(screenX, screenY);
        if (cu < 0 || cu > 1 || cv < 0 || cv > 1) return;
        var (u, v) = LensWarp.For(Adjust.Value, src.Width, src.Height).ToSource(cu, cv);
        float radius = Math.Clamp((float)(SpotSize / 100.0), HealSpot.MinRadius, HealSpot.MaxRadius);
        float pixels = Math.Max(2f, radius * Math.Max(src.Width, src.Height));
        var (dx, dy) = HealSet.FindDonor(src, (float)(u * src.Width), (float)(v * src.Height), pixels);
        Adjust.AddSpot(new HealSpot((float)u, (float)v, radius, dx / src.Width, dy / src.Height, SpotModeIndex == 1));
    }
}
