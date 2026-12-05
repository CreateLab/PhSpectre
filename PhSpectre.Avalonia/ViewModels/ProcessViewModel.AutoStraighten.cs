using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Localization;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    [ObservableProperty] private string _straightenStatus = "";
    public bool HasStraightenStatus => StraightenStatus.Length > 0;
    partial void OnStraightenStatusChanged(string value) => OnPropertyChanged(nameof(HasStraightenStatus));

    [RelayCommand]
    private Task AutoStraighten() => TryAutoStraighten();

    public async Task<bool> TryAutoStraighten()
    {
        var src = _source;
        if (src == null) return false;
        StraightenStatus = "";
        var copy = src.Clone();
        var found = await Task.Run(() => { using (copy) return HorizonDetector.Detect(copy, PhotoAdjust.MaxStraighten); });
        if (!ReferenceEquals(src, _source)) return false;
        if (found is not { } angle)
        {
            StraightenStatus = Loc.T("No clear horizon or vertical lines found.");
            return false;
        }
        Adjust.Apply(Adjust.Value with { Straighten = angle }, geometry: true);
        StraightenStatus = angle == 0f
            ? Loc.T("The photo is already level.")
            : Loc.F("Straightened by {0}°.", Math.Abs(angle).ToString("0.0", CultureInfo.CurrentCulture));
        return true;
    }
}
