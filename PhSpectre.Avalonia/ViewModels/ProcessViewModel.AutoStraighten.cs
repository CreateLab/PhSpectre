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
        var lens = Adjust.Value;
        // Copied here: opening another photo disposes _source on this thread while the detector would still read it.
        var own = src.Clone();
        var found = await Task.Run(() =>
        {
            using var copy = lens.HasLens ? LensWarp.For(lens, own.Width, own.Height).Apply(own) : own;
            if (!ReferenceEquals(copy, own)) own.Dispose();
            return HorizonDetector.Detect(copy, PhotoAdjust.MaxStraighten);
        });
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
