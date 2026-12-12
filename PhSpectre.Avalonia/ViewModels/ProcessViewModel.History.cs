using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using global::Avalonia.Threading;
using PhSpectre.ColorGrading;
using PhSpectre.Rendering;
using PhSpectre.Services;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    private readonly List<PhotoEdit> _undo = [];
    private readonly List<PhotoEdit> _redo = [];
    private static PhotoEdit Blank => new(null, 100, true, null, 100, true, null, false, new PhotoAdjust());
    private PhotoEdit _committed = Blank;
    private DispatcherTimer? _commitTimer;
    private bool _restoring;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    private PhotoEdit Capture() => new(_presetEntry?.Id, PresetStrength, PresetEnabled, _lutEntry?.Id, LutStrength, LutEnabled,
        CurrentFrame(ignoreEnabled: true), FrameEnabled, CurrentAdjustSettings(),
        _savedEntry?.Id, SavedStrength, SavedEnabled, Masks.Value);

    private void CommitSoon()
    {
        _commitTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _commitTimer.Stop();
        _commitTimer.Tick -= OnCommitTick;
        _commitTimer.Tick += OnCommitTick;
        _commitTimer.Start();
    }

    private void OnCommitTick(object? s, EventArgs e) { _commitTimer?.Stop(); CommitNow(); }

    internal void CommitPending()
    {
        if (_commitTimer is { IsEnabled: true }) CommitNow();
    }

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
        CommitNow();
        if (_redo.Count == 0) return;
        _undo.Add(_committed);
        Restore(_redo[^1]);
        _redo.RemoveAt(_redo.Count - 1);
    }

    [RelayCommand]
    public void ResetAll()
    {
        if (_source == null) return;
        CommitNow();
        Show(Blank);
        AdjustChanged(false);
        FrameChanged(false);
        LayersChanged();
        MarkActive();
        CommitNow();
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
            Masks.Load(s.Masks);
            _applyingFrame = true; SelectedFrame = null; _applyingFrame = false;
        }
        finally { _restoring = false; }
    }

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
