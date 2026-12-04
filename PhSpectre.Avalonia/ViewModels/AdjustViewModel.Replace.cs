using CommunityToolkit.Mvvm.Input;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public sealed partial class AdjustViewModel
{
    private ColorReplace CurrentReplace => Value.Replace ?? new ColorReplace();

    private void SetReplace(ColorReplace next, string name) => Set(Value with { Replace = ColorReplace.Normalize(next) }, name: name);

    public double ReplaceCenter { get => CurrentReplace.Center; set => SetReplace(CurrentReplace with { Center = (float)value }, nameof(ReplaceCenter)); }
    public double ReplaceWidth { get => CurrentReplace.Width; set => SetReplace(CurrentReplace with { Width = (float)value }, nameof(ReplaceWidth)); }
    public double ReplaceSoftness { get => CurrentReplace.Softness; set => SetReplace(CurrentReplace with { Softness = (float)value }, nameof(ReplaceSoftness)); }
    public double ReplaceHue { get => CurrentReplace.Hue; set => SetReplace(CurrentReplace with { Hue = (float)value }, nameof(ReplaceHue)); }
    public double ReplaceSaturation { get => CurrentReplace.Saturation; set => SetReplace(CurrentReplace with { Saturation = (float)value }, nameof(ReplaceSaturation)); }
    public double ReplaceLuminance { get => CurrentReplace.Luminance; set => SetReplace(CurrentReplace with { Luminance = (float)value }, nameof(ReplaceLuminance)); }

    public bool HasReplace => Value.Replace is { IsNeutral: false };

    [RelayCommand]
    private void ResetReplace() => Apply(Value with { Replace = null });
}
