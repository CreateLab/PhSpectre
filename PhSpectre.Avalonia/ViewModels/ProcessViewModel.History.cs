using PhSpectre.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using global::Avalonia.Media.Imaging;
using global::Avalonia.Threading;
using PhSpectre.ColorGrading;
using PhSpectre.Rendering;
using PhSpectre.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Avalonia.ViewModels;

// Undo and redo.
public partial class ProcessViewModel
{
    private readonly List<PhotoEdit> _undo = [];
    private readonly List<PhotoEdit> _redo = [];
    private PhotoEdit _committed = new(null, 100, true, null, 100, true, null, false, new PhotoAdjust());
    private DispatcherTimer? _commitTimer;
    private bool _restoring;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    // Captured while off too, so re-enabling keeps the settings.
    private PhotoEdit Capture() => new(_presetEntry?.Id, PresetStrength, PresetEnabled, _lutEntry?.Id, LutStrength, LutEnabled,
        CurrentFrame(ignoreEnabled: true), FrameEnabled, CurrentAdjustSettings(),
        _savedEntry?.Id, SavedStrength, SavedEnabled);

    // One history step once a slider drag settles.
    private void CommitSoon()
    {
        _commitTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _commitTimer.Stop();
        _commitTimer.Tick -= OnCommitTick;
        _commitTimer.Tick += OnCommitTick;
        _commitTimer.Start();
    }

    private void OnCommitTick(object? s, EventArgs e) { _commitTimer?.Stop(); CommitNow(); }

    private void CommitNow()
    {
        _commitTimer?.Stop();
        var now = Capture();
        if (now == _committed) return;
        _undo.Add(_committed);
        if (_undo.Count > 100) _undo.RemoveAt(0);
        _redo.Clear();
        _committed = now;
        SaveEdit(now);
        NotifyHistory();
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        CommitNow();
        if (_undo.Count == 0) return;
        _redo.Add(_committed);
        Restore(_undo[^1]);
        _undo.RemoveAt(_undo.Count - 1);
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        if (_redo.Count == 0) return;
        _undo.Add(_committed);
        Restore(_redo[^1]);
        _redo.RemoveAt(_redo.Count - 1);
    }

    private void Restore(PhotoEdit s)
    {
        Show(s);
        _committed = s;
        SaveEdit(s);
        AdjustChanged(false);
        FrameChanged(false);
        LayersChanged();
        MarkActive();
        NotifyHistory();
    }

    // Puts an edit on the controls without making an undo step.
    private void Show(PhotoEdit s)
    {
        _restoring = true;
        try
        {
            SetLayer(s.PresetId, GradeKind.Preset);
            SetLayer(s.LutId, GradeKind.Lut);
            SetLayer(s.SavedId, GradeKind.Look);
            SavedStrength = s.SavedStrength; SavedEnabled = s.SavedOn;
            PresetStrength = s.PresetStrength; PresetEnabled = s.PresetOn;
            LutStrength = s.LutStrength; LutEnabled = s.LutOn;
            if (s.Frame is { } fr)
            {
                FrameThickness = fr.ThicknessPercent; FrameBottom = fr.BottomExtraPercent; FrameColorHex = fr.ColorHex;
                FrameAspectIndex = Math.Max(0, Array.FindIndex(PhotoFrame.AspectChoices, a => a.Ratio == fr.Aspect));
            }
            FrameEnabled = s.FrameOn;
            Adjust.Load(s.Adjust);
            _applyingFrame = true; SelectedFrame = null; _applyingFrame = false;
        }
        finally { _restoring = false; }
    }

    // A deleted library file restores as an empty layer.
    private void SetLayer(string? id, GradeKind kind)
    {
        var entry = id == null ? null : Grades.Entries.FirstOrDefault(e => e.Id == id);
        object? obj = null;
        if (entry != null && !TryLoad(entry, out obj, out _)) entry = null;
        if (kind == GradeKind.Preset) { _presetEntry = entry; _preset = obj as LrPreset; }
        else if (kind == GradeKind.Lut) { _lutEntry = entry; _lut = obj as CubeLut; }
        else { _savedEntry = entry; _saved = obj as SavedLook; }
    }

    private void NotifyHistory()
    {
        OnPropertyChanged(nameof(CanUndo)); OnPropertyChanged(nameof(CanRedo));
        UndoCommand.NotifyCanExecuteChanged(); RedoCommand.NotifyCanExecuteChanged();
    }
}
