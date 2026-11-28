using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.ColorGrading;
using PhSpectre.Localization;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    private SavedLook? _saved;
    private GradeEntry? _savedEntry;

    [ObservableProperty] private double _savedStrength = 100;
    [ObservableProperty] private bool _savedEnabled = true;
    [ObservableProperty] private string _newLookName = "";

    public bool HasSaved => _savedEntry != null;
    public string SavedName => _savedEntry?.Name ?? "";

    partial void OnSavedStrengthChanged(double value) => LayersChanged(commit: false);
    partial void OnSavedEnabledChanged(bool value) => LayersChanged();

    [RelayCommand] private void ClearSaved() { RemoveSaved(); LayersChanged(); CommitNow(); MarkActive(); }

    private void RemoveSaved() { _saved = null; _savedEntry = null; SavedStrength = 100; }

    public bool CanSaveLook => HasPhoto && !HasSaved
        && ((HasPreset && PresetEnabled) || (HasLut && LutEnabled)
            || !SavedLook.LookPart(Adjust.Value.Normalized()).IsNoOp);

    [RelayCommand]
    private void SaveLook()
    {
        if (!CanSaveLook) return;
        var name = NewLookName.Trim();
        if (name.Length == 0) name = Loc.F("My look {0}", Grades.Entries.Count(e => e.Kind == GradeKind.Look) + 1);
        try
        {
            var preset = _presetEntry != null && PresetEnabled && PresetStrength > 0 ? Grades.ReadBytes(_presetEntry) : null;
            var lut = _lutEntry != null && LutEnabled && LutStrength > 0 ? Grades.ReadBytes(_lutEntry) : null;
            var file = SavedLook.Pack(name, Adjust.Value, preset, (float)(PresetStrength / 100), lut, (float)(LutStrength / 100));
            var result = Grades.Add(name, file);
            ImportStatus = result.Error ?? Loc.F("Saved the look “{0}”.", result.Entry!.Name);
        }
        catch (System.Exception e) when (e is IOException or System.UnauthorizedAccessException)
        {
            ImportStatus = Loc.F("Couldn't save: {0}", e.Message);
        }
        NewLookName = "";
        RefreshLibrary();
    }

    public byte[]? LookFile(GradeItemViewModel item)
    {
        try { return item.Entry.Kind == GradeKind.Look ? Grades.ReadBytes(item.Entry) : null; }
        catch (System.Exception e) when (e is IOException or System.UnauthorizedAccessException)
        {
            ImportStatus = Loc.F("Couldn't save: {0}", e.Message);
            return null;
        }
    }
}
