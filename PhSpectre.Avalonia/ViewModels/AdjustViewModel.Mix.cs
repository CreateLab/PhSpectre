using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Rendering;
using global::Avalonia.Media;

namespace PhSpectre.Avalonia.ViewModels;

public sealed partial class AdjustViewModel
{
    [ObservableProperty] private int _colorPage;
    [ObservableProperty] private int _mixChannel;
    [ObservableProperty] private int _curveChannel;

    public bool ColorIsBasic => ColorPage == 0;
    public bool ColorIsHsl => ColorPage == 1;
    public bool ColorIsReplace => ColorPage == 2;
    public bool ColorIsCurves => ColorPage == 3;
    public bool ColorIsGrade => ColorPage == 4;

    partial void OnColorPageChanged(int value)
    {
        OnPropertyChanged(nameof(ColorIsBasic)); OnPropertyChanged(nameof(ColorIsHsl)); OnPropertyChanged(nameof(ColorIsReplace)); OnPropertyChanged(nameof(ColorIsCurves)); OnPropertyChanged(nameof(ColorIsGrade));
    }

    partial void OnMixChannelChanged(int value)
    {
        OnPropertyChanged(nameof(Band0)); OnPropertyChanged(nameof(Band1)); OnPropertyChanged(nameof(Band2)); OnPropertyChanged(nameof(Band3));
        OnPropertyChanged(nameof(Band4)); OnPropertyChanged(nameof(Band5)); OnPropertyChanged(nameof(Band6)); OnPropertyChanged(nameof(Band7));
        OnPropertyChanged(nameof(Track0)); OnPropertyChanged(nameof(Track1)); OnPropertyChanged(nameof(Track2)); OnPropertyChanged(nameof(Track3));
        OnPropertyChanged(nameof(Track4)); OnPropertyChanged(nameof(Track5)); OnPropertyChanged(nameof(Track6)); OnPropertyChanged(nameof(Track7));
    }

    public string Track0 => Track(0);
    public string Track1 => Track(1);
    public string Track2 => Track(2);
    public string Track3 => Track(3);
    public string Track4 => Track(4);
    public string Track5 => Track(5);
    public string Track6 => Track(6);
    public string Track7 => Track(7);

    private static readonly double[] BandHues = [0, 30, 60, 120, 180, 240, 270, 300];

    private string Track(int band)
    {
        double hue = BandHues[band];
        return MixChannel switch
        {
            1 => $"{Hex(hue, 0, 0.6)},{Hex(hue, 0.9, 0.9)}",
            2 => $"{Hex(hue, 0.85, 0.25)},{Hex(hue, 0.8, 0.8)},{Hex(hue, 0.25, 1)}",
            _ => $"{Hex(hue - 30, 0.8, 0.9)},{Hex(hue, 0.8, 0.9)},{Hex(hue + 30, 0.8, 0.9)}",
        };
    }

    private static string Hex(double hue, double saturation, double value)
    {
        var colour = new HsvColor(1, (hue % 360 + 360) % 360, saturation, value).ToRgb();
        return $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
    }

    partial void OnCurveChannelChanged(int value) => OnPropertyChanged(nameof(CurvePoints));

    private ColorMix CurrentMix => Value.Mix ?? new ColorMix();

    private double GetBand(int band) => CurrentMix.Band(System.Math.Max(0, MixChannel), band);

    private void SetBand(int band, double value, string name) =>
        Set(Value with { Mix = ColorMix.Normalize(CurrentMix.WithBand(System.Math.Max(0, MixChannel), band, (float)value)) }, name: name);

    public double Band0 { get => GetBand(0); set => SetBand(0, value, nameof(Band0)); }
    public double Band1 { get => GetBand(1); set => SetBand(1, value, nameof(Band1)); }
    public double Band2 { get => GetBand(2); set => SetBand(2, value, nameof(Band2)); }
    public double Band3 { get => GetBand(3); set => SetBand(3, value, nameof(Band3)); }
    public double Band4 { get => GetBand(4); set => SetBand(4, value, nameof(Band4)); }
    public double Band5 { get => GetBand(5); set => SetBand(5, value, nameof(Band5)); }
    public double Band6 { get => GetBand(6); set => SetBand(6, value, nameof(Band6)); }
    public double Band7 { get => GetBand(7); set => SetBand(7, value, nameof(Band7)); }

    public IReadOnlyList<CurvePoint> CurvePoints
    {
        get => CurrentMix.Curve(CurveChannel);
        set => Set(Value with { Mix = ColorMix.Normalize(CurrentMix.WithCurve(System.Math.Max(0, CurveChannel), value)) }, name: nameof(CurvePoints));
    }

    [RelayCommand]
    private void ResetCurve() =>
        Apply(Value with { Mix = ColorMix.Normalize(CurrentMix.WithCurve(System.Math.Max(0, CurveChannel), new ColorMix().Master)) });
}
