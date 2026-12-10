using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Avalonia.Models;
using PhSpectre.ColorGrading;
using PhSpectre.Localization;
using PhSpectre.Rendering;
using PhSpectre.Services;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    private PhotoEditStore? _editStore;
    private PhotoEditStore Edits => _editStore ??= new PhotoEditStore(Path.Combine(LibraryRoot, "edits.json"));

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

    private void OpenEdit(PhotoEdit? stored)
    {
        _commitTimer?.Stop();
        _undo.Clear(); _redo.Clear();
        if (stored != null) Show(stored);
        else { Adjust.Load(new PhotoAdjust()); Masks.Load(null); }
        _committed = Capture();
        CopyStatus = "";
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
        RefreshSnapshots();
    }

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
        await WriteEditAsync(copied, null, files);
        CopyStatus = Loc.N(files.Count, "Pasted to {0} photo.", "Pasted to {0} photos.");
    }

    internal Task ApplyCurrentEditAsync(IReadOnlyList<FileEntry> files, Func<FileEntry, PhotoAdjust, PhotoAdjust> tweak)
    {
        CommitNow();
        return WriteEditAsync(Capture(), _photoKey, files, tweak);
    }

    private async Task WriteEditAsync(PhotoEdit source, string? sourceKey, IReadOnlyList<FileEntry> files,
        Func<FileEntry, PhotoAdjust, PhotoAdjust>? tweak = null)
    {
        var targets = await Task.Run(() => files.Select(f => (File: f, Key: PhotoEditStore.KeyFor(f.FullPath, f.FileName))).ToList());
        CommitNow();
        PhotoEdit Merged(FileEntry file, string key, PhotoEdit? own)
        {
            var edit = key == sourceKey ? own ?? source : source.WithGeometryOf(own?.Adjust);
            return tweak == null ? edit : edit with { Adjust = tweak(file, edit.Adjust) };
        }

        var stored = targets.Where(t => t.Key != _photoKey).Select(t => (t.Key, Merged(t.File, t.Key, Edits.Get(t.Key)))).ToList();
        Edits.SetMany(stored);
        foreach (var shown in targets.Where(t => t.Key == _photoKey).Take(1))
        {
            var next = Merged(shown.File, shown.Key, _committed);
            if (next == _committed) continue;
            _undo.Add(_committed);
            _redo.Clear();
            Restore(next);
        }
    }
}
