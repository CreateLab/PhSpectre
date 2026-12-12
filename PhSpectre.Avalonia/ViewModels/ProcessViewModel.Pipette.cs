using System;
using System.Numerics;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Localization;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    private PointKind? _picking;
    private string _pickStatus = "";

    public bool PickingGray { get => _picking == PointKind.Gray; set => SetPick(PointKind.Gray, value); }
    public bool PickingBlack { get => _picking == PointKind.Black; set => SetPick(PointKind.Black, value); }
    public bool PickingWhite { get => _picking == PointKind.White; set => SetPick(PointKind.White, value); }
    public bool IsPicking => _picking != null;

    public bool PickShown => HasPhoto && _picking is { } kind && _settings.EditTab == 0 && !ShowOriginal && !PanHeld
        && (kind == PointKind.Gray ? LookIsColor && Adjust.ColorIsBasic : LookIsLight);

    public string PickStatus
    {
        get => _pickStatus;
        private set
        {
            if (_pickStatus == value) return;
            _pickStatus = value;
            OnPropertyChanged(); OnPropertyChanged(nameof(HasPickStatus));
        }
    }
    public bool HasPickStatus => _pickStatus.Length > 0;

    public void StopPicking()
    {
        PickStatus = "";
        if (_picking is { } kind) SetPick(kind, false);
    }

    private void SetPick(PointKind kind, bool on)
    {
        var next = on ? kind : _picking == kind ? null : _picking;
        if (next == _picking) return;
        _picking = next;
        PickStatus = "";
        if (on) SpotTool = false;
        OnPropertyChanged(nameof(PickingGray)); OnPropertyChanged(nameof(PickingBlack)); OnPropertyChanged(nameof(PickingWhite));
        OnPropertyChanged(nameof(IsPicking)); OnPropertyChanged(nameof(PickShown));
        ViewChanged?.Invoke();
    }

    public Vector3? PickSampleAt(double screenX, double screenY)
    {
        if (!PickShown || _source is not { } src || ScreenMapping() is not { } map) return null;
        var picture = Picture;
        var (x, y) = View.ToImage(Space, screenX, screenY);
        double px = x * picture.Size.Width - picture.Photo.X, py = y * picture.Size.Height - picture.Photo.Y;
        if (px < 0 || py < 0 || px >= picture.Photo.Width || py >= picture.Photo.Height) return null;
        var (cu, cv) = map.ToSource(screenX, screenY);
        var (u, v) = LensWarp.For(Adjust.Value, src.Width, src.Height).ToSource(cu, cv);
        return u < 0 || u >= 1 || v < 0 || v >= 1 ? null : PointPick.Sample(src, Adjust.Value, u, v);
    }

    public void PickAt(double screenX, double screenY)
    {
        if (_picking is not { } kind || PickSampleAt(screenX, screenY) is not { } sample) return;
        var (next, outcome) = PointPick.Apply(Adjust.Value, kind, sample);
        PickStatus = outcome switch
        {
            PickOutcome.BrightnessOnly => Loc.T("This spot is clearly coloured, so only brightness was set."),
            PickOutcome.OutOfRange => Loc.T("The cast is stronger than the sliders can fix; they are set as far as they go."),
            PickOutcome.Clipped => Loc.T("This spot is blown out. Pick a darker one."),
            PickOutcome.TooDark => Loc.T("This spot is too dark. Pick a lighter one."),
            PickOutcome.NotBright => Loc.T("This spot is not bright enough for a white point."),
            PickOutcome.NotDark => Loc.T("This spot is not dark enough for a black point."),
            _ => ""
        };
        if (!PointPick.Changed(outcome)) return;
        CommitNow();
        Adjust.Apply(next);
    }

    [RelayCommand]
    private async Task SuggestColor()
    {
        var src = _source;
        if (src == null) return;
        var adjust = CurrentAdjustSettings();
        var sources = SourcesFor(src);
        var copy = src.Clone();
        var found = await Task.Run(() =>
        {
            using (copy)
            {
                SkinMask? skin = null;
                try { skin = sources.Skin(copy); }
                catch (Exception e) { Services.AppLogger.LogError("Skin detection failed", e); }
                return AutoColor.Suggest(copy, adjust, skin);
            }
        });
        if (!ReferenceEquals(src, _source)) return;
        CommitNow();
        PickStatus = "";
        Adjust.Apply(Adjust.Value with { Temperature = found.Temperature, Tint = found.Tint, Vibrance = found.Vibrance });
    }
}
