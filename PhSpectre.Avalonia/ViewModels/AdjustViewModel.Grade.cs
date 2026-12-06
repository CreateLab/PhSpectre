using CommunityToolkit.Mvvm.Input;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public sealed partial class AdjustViewModel
{
    private ColorGrade CurrentGrade => Value.Grade ?? new ColorGrade();

    private void SetGrade(ColorGrade next, string name) => Set(Value with { Grade = ColorGrade.Normalize(next) }, name: name);

    public double GradeShadowHue { get => CurrentGrade.ShadowHue; set => SetGrade(CurrentGrade with { ShadowHue = (float)value }, nameof(GradeShadowHue)); }
    public double GradeShadowAmount { get => CurrentGrade.ShadowAmount; set => SetGrade(CurrentGrade with { ShadowAmount = (float)value }, nameof(GradeShadowAmount)); }
    public double GradeMidHue { get => CurrentGrade.MidHue; set => SetGrade(CurrentGrade with { MidHue = (float)value }, nameof(GradeMidHue)); }
    public double GradeMidAmount { get => CurrentGrade.MidAmount; set => SetGrade(CurrentGrade with { MidAmount = (float)value }, nameof(GradeMidAmount)); }
    public double GradeHighHue { get => CurrentGrade.HighHue; set => SetGrade(CurrentGrade with { HighHue = (float)value }, nameof(GradeHighHue)); }
    public double GradeHighAmount { get => CurrentGrade.HighAmount; set => SetGrade(CurrentGrade with { HighAmount = (float)value }, nameof(GradeHighAmount)); }
    public double GradeBalance { get => CurrentGrade.Balance; set => SetGrade(CurrentGrade with { Balance = (float)value }, nameof(GradeBalance)); }

    public bool HasGrade => Value.Grade is { IsNeutral: false };

    [RelayCommand]
    private void ResetGrade() => Apply(Value with { Grade = null });
}
