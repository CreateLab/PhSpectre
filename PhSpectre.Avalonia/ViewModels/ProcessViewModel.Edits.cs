using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.ColorGrading;
using PhSpectre.Localization;
using PhSpectre.Rendering;
using PhSpectre.Services;

namespace PhSpectre.Avalonia.ViewModels;

// Every photo keeps its own settings, and they can be copied to others.
public partial class ProcessViewModel
{
    private PhotoEditStore? _editStore;
    private PhotoEditStore Edits => _editStore ??= new PhotoEditStore(Path.Combine(LibraryRoot, "edits.json"));

    // Of the open photo; null while there is none.
    private string? _photoKey;
    private PhotoEdit? _clipboard;

    [ObservableProperty] private string _copyStatus = "";
    public bool HasCopyStatus => CopyStatus.Length > 0;
    partial void OnCopyStatusChanged(string value) => OnPropertyChanged(nameof(HasCopyStatus));

    public bool CanPaste => _clipboard != null && HasPhoto;
    public bool CanPasteAll => _clipboard != null && PhotoCount > 1;
    public string PasteAllText => Loc.N(PhotoCount, "Paste to all {0} photo", "Paste to all {0} photos");

    private void RaisePaste()
    {
        OnPropertyChanged(nameof(CanPaste)); OnPropertyChanged(nameof(CanPasteAll)); OnPropertyChanged(nameof(PasteAllText));
    }

    private void SaveEdit(PhotoEdit edit)
    {
        if (_photoKey != null) Edits.Set(_photoKey, edit);
    }

    // A photo with edits of its own gets them back. Another one starts unadjusted; Look and border carry over.
    private void OpenEdit(PhotoEdit? stored)
    {
        _commitTimer?.Stop();
        // History belongs to the open photo: undo must not bring another photo's crop or sliders onto this one.
        _undo.Clear(); _redo.Clear();
        if (stored != null) Show(stored);
        else Adjust.Load(new PhotoAdjust());
        _committed = Capture();
        CopyStatus = "";
        // Everything that follows the controls, without saving or an undo step.
        _restoring = true;
        try
        {
            FrameChanged(false);
            LayersChanged();
            MarkActive();
        }
        finally { _restoring = false; }
        OnPropertyChanged(nameof(SuggestedExportName)); OnPropertyChanged(nameof(CanSaveLook));
        NotifyHistory();
        RaisePaste();
    }

    // A deleted library file leaves its layer empty.
    private GradeStack StackOf(PhotoEdit edit)
    {
        object? Load(string? id) =>
            id != null && Grades.Entries.FirstOrDefault(e => e.Id == id) is { } entry && TryLoad(entry, out var value, out _) ? value : null;

        return new GradeStack
        {
            Preset = Load(edit.PresetId) as LrPreset, PresetStrength = (float)(edit.PresetStrength / 100), PresetEnabled = edit.PresetOn,
            Lut = Load(edit.LutId) as CubeLut, LutStrength = (float)(edit.LutStrength / 100), LutEnabled = edit.LutOn,
            Saved = Load(edit.SavedId) as SavedLook, SavedStrength = (float)(edit.SavedStrength / 100), SavedEnabled = edit.SavedOn,
        };
    }

    [RelayCommand]
    private void CopySettings()
    {
        if (!HasPhoto) return;
        CommitNow();
        _clipboard = Capture();
        CopyStatus = Loc.T("Settings copied.");
        RaisePaste();
    }

    [RelayCommand]
    private void PasteSettings()
    {
        if (_clipboard == null || !HasPhoto) return;
        CommitNow();
        var pasted = _clipboard.WithGeometryOf(Adjust.Value);
        if (pasted == _committed) return;
        _undo.Add(_committed);
        _redo.Clear();
        Restore(pasted);
    }

    [RelayCommand]
    private async Task PasteSettingsToAll()
    {
        if (_clipboard is not { } copied) return;
        var files = _settings.PhotosProvider?.Invoke().ToList();
        if (files == null || files.Count == 0) return;
        var keys = await Task.Run(() => files.Select(f => PhotoEditStore.KeyFor(f.FullPath, f.FileName)).ToList());
        PasteSettings(); // the open photo, as an undo step
        // Each photo keeps its own crop.
        Edits.SetMany(keys.Where(k => k != _photoKey).Select(k => (k, copied.WithGeometryOf(Edits.Get(k)?.Adjust))));
        CopyStatus = Loc.N(files.Count, "Pasted to {0} photo.", "Pasted to {0} photos.");
    }
}
