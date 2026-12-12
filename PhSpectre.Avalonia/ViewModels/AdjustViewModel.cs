using System;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public readonly record struct AdjustChange(bool Commit, bool Geometry);

public sealed partial class AdjustViewModel : ObservableObject
{
    public PhotoAdjust Value { get; private set; } = new();

    public event Action<AdjustChange>? Changed;

    public double MaxStraighten => PhotoAdjust.MaxStraighten;
    public double MaxExposure => PhotoAdjust.MaxExposure;
    public double MaxZoom => PhotoAdjust.MaxZoom;

    public bool HasBlackPoint => Value.Points?.Black != null;
    public bool HasWhitePoint => Value.Points?.White != null;

    [RelayCommand] private void ClearBlackPoint() => Apply(Value with { Points = LevelPoints.Normalize(Value.Points! with { Black = null }) });
    [RelayCommand] private void ClearWhitePoint() => Apply(Value with { Points = LevelPoints.Normalize(Value.Points! with { White = null }) });

    public int Quarter { get => Value.Quarter; set => Set(Value with { Quarter = value, PanX = 0, PanY = 0 }, commit: true, geometry: true); }
    public double Straighten { get => Value.Straighten; set => Set(Value with { Straighten = (float)value }, geometry: true); }
    public double Zoom { get => Value.Zoom; set => Set(Value with { Zoom = (float)value }, geometry: true); }
    public double PanX { get => Value.PanX; set => Set(Value with { PanX = (float)value }, geometry: true); }
    public double PanY { get => Value.PanY; set => Set(Value with { PanY = (float)value }, geometry: true); }
    public double Distortion { get => Value.Distortion; set => Set(Value with { Distortion = (float)value }, geometry: true); }
    public double KeystoneV { get => Value.KeystoneV; set => Set(Value with { KeystoneV = (float)value }, geometry: true); }
    public double KeystoneH { get => Value.KeystoneH; set => Set(Value with { KeystoneH = (float)value }, geometry: true); }

    private LensProfile? _available;
    public LensProfile? Available
    {
        get => _available;
        set
        {
            _available = value;
            OnPropertyChanged(nameof(HasLensProfile)); OnPropertyChanged(nameof(LensProfileName)); OnPropertyChanged(nameof(UseLensProfile));
        }
    }
    public bool HasLensProfile => _available != null || Value.Profile != null;
    public string LensProfileName => (Value.Profile ?? _available)?.Name ?? "";
    public bool UseLensProfile { get => Value.Profile != null; set => Set(Value with { Profile = value ? _available ?? Value.Profile : null }, commit: true, geometry: true); }
    public int CropIndex
    {
        get => Math.Max(0, Array.FindIndex(PhotoAdjust.CropChoices, c => c.Ratio == Value.Aspect));
        set { if (value >= 0 && value < PhotoAdjust.CropChoices.Length) Set(Value with { Aspect = PhotoAdjust.CropChoices[value].Ratio }, commit: true, geometry: true); }
    }

    public double Exposure { get => Value.Exposure; set => Set(Value with { Exposure = (float)value }); }
    public double Contrast { get => Value.Contrast; set => Set(Value with { Contrast = (float)value }); }
    public double Highlights { get => Value.Highlights; set => Set(Value with { Highlights = (float)value }); }
    public double Shadows { get => Value.Shadows; set => Set(Value with { Shadows = (float)value }); }
    public double Whites { get => Value.Whites; set => Set(Value with { Whites = (float)value }); }
    public double Blacks { get => Value.Blacks; set => Set(Value with { Blacks = (float)value }); }

    public double Saturation { get => Value.Saturation; set => Set(Value with { Saturation = (float)value }); }
    public double Vibrance { get => Value.Vibrance; set => Set(Value with { Vibrance = (float)value }); }
    public double Temperature { get => Value.Temperature; set => Set(Value with { Temperature = (float)value }); }
    public double Tint { get => Value.Tint; set => Set(Value with { Tint = (float)value }); }

    public double Sharpness { get => Value.Sharpness; set => Set(Value with { Sharpness = (float)value }); }
    public double Clarity { get => Value.Clarity; set => Set(Value with { Clarity = (float)value }); }
    public double Texture { get => Value.Texture; set => Set(Value with { Texture = (float)value }); }
    public double Dehaze { get => Value.Dehaze; set => Set(Value with { Dehaze = (float)value }); }
    public double Defringe { get => Value.Defringe; set => Set(Value with { Defringe = (float)value }); }
    public double Vignette { get => Value.Vignette; set => Set(Value with { Vignette = (float)value }); }
    public double Grain { get => Value.Grain; set => Set(Value with { Grain = (float)value }); }
    public double Glow { get => Value.Glow; set => Set(Value with { Glow = (float)value }); }
    public double Halation { get => Value.Halation; set => Set(Value with { Halation = (float)value }); }
    public double AiDenoise { get => Value.AiDenoise; set => Set(Value with { AiDenoise = (float)value }); }
    public double NoiseLuma { get => Value.NoiseLuma; set => Set(Value with { NoiseLuma = (float)value }); }
    public double NoiseColor { get => Value.NoiseColor; set => Set(Value with { NoiseColor = (float)value }); }
    public double SkinSmoothing { get => Value.SkinSmoothing; set => Set(Value with { SkinSmoothing = (float)value }); }

    public double BackgroundBlur { get => Value.BackgroundBlur; set => Set(Value with { BackgroundBlur = (float)value }); }
    public double BackgroundLight { get => Value.BackgroundLight; set => Set(Value with { BackgroundLight = (float)value }); }
    public double BackgroundSaturation { get => Value.BackgroundSaturation; set => Set(Value with { BackgroundSaturation = (float)value }); }

    public bool HasGeometry => Value.Normalized() is { HasGeometry: true } or { HasLens: true };
    public bool HasLight => Value.Normalized().HasLight;
    public bool HasColor => Value.Normalized().HasColor;
    public bool HasEffects => WithoutPortrait(Value).Normalized().HasEffects;
    public bool HasPortrait => Value.NeedsMask;
    public bool HasAiDenoise => Value.Normalized().HasAiDenoise;

    [RelayCommand] private void EnableAiDenoise() => Apply(Value with { AiDenoise = 100 });

    [RelayCommand] private void RotateLeft() => Quarter = (Quarter + (Mirrored ? 1 : 3)) % 4;
    [RelayCommand] private void RotateRight() => Quarter = (Quarter + (Mirrored ? 3 : 1)) % 4;
    private bool Mirrored => Value.FlipHorizontal != Value.FlipVertical;

    [RelayCommand] private void FlipHorizontal() => Apply(Value with { FlipHorizontal = !Value.FlipHorizontal }, geometry: true);
    [RelayCommand] private void FlipVertical() => Apply(Value with { FlipVertical = !Value.FlipVertical }, geometry: true);

    [RelayCommand]
    private void ResetGeometry() => Apply(Value with { Quarter = 0, FlipHorizontal = false, FlipVertical = false, Straighten = 0, Zoom = 1, Aspect = null, PanX = 0, PanY = 0, Distortion = 0, KeystoneV = 0, KeystoneH = 0, Profile = null }, geometry: true);

    [RelayCommand]
    private void ResetLight() => Apply(Value with { Exposure = 0, Contrast = 0, Highlights = 0, Shadows = 0, Whites = 0, Blacks = 0, Points = null });

    [RelayCommand]
    private void ResetColor() => Apply(Value with { Saturation = 0, Vibrance = 0, Temperature = 0, Tint = 0, Replace = null, Grade = null });

    [RelayCommand]
    private void ResetEffects() => Apply(Value with
    {
        Sharpness = 0, Clarity = 0, Texture = 0, Dehaze = 0, Defringe = 0, Vignette = 0, Grain = 0, Glow = 0, Halation = 0, AiDenoise = 0, NoiseLuma = 0, NoiseColor = 0
    });

    [RelayCommand]
    private void ResetPortrait() => Apply(WithoutPortrait(Value));

    private static PhotoAdjust WithoutPortrait(PhotoAdjust value) =>
        value with { SkinSmoothing = 0, BackgroundBlur = 0, BackgroundLight = 0, BackgroundSaturation = 0 };

    public void Apply(PhotoAdjust value, bool geometry = false) => Set(value, commit: true, geometry, all: true);

    public void Load(PhotoAdjust value)
    {
        Value = value;
        OnPropertyChanged(string.Empty);
    }

    public void Place(float x, float y)
    {
        if (Value.PanX == x && Value.PanY == y) return;
        Value = Value with { PanX = x, PanY = y };
        OnPropertyChanged(nameof(PanX)); OnPropertyChanged(nameof(PanY)); OnPropertyChanged(nameof(HasGeometry));
    }

    private void Set(PhotoAdjust next, bool commit = false, bool geometry = false, bool all = false,
        [CallerMemberName] string name = "")
    {
        if (next == Value) return;
        Value = next;
        if (all || name == nameof(Quarter)) OnPropertyChanged(string.Empty);
        else
        {
            OnPropertyChanged(name);
            OnPropertyChanged(nameof(HasGeometry)); OnPropertyChanged(nameof(HasLight));
            OnPropertyChanged(nameof(HasColor)); OnPropertyChanged(nameof(HasEffects)); OnPropertyChanged(nameof(HasAiDenoise)); OnPropertyChanged(nameof(HasPortrait)); OnPropertyChanged(nameof(HasReplace)); OnPropertyChanged(nameof(HasGrade));
        }
        Changed?.Invoke(new AdjustChange(commit, geometry));
    }
}
