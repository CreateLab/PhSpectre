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
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Avalonia.ViewModels;

// The border around the picture.
public partial class ProcessViewModel
{
    // Frame, the last layer
    private PhotoFrameStore? _frameStore;
    private PhotoFrameStore FrameStore => _frameStore ??= new PhotoFrameStore(Path.Combine(LibraryRoot, "frames.json"));
    private bool _applyingFrame;
    private string _validColorHex = "#FFFFFF";

    public ObservableCollection<PhotoFrame> Frames { get; } = [];
    public IReadOnlyList<string> AspectLabels { get; } = PhotoFrame.AspectChoices.Select(a => Loc.T(a.Label)).ToList();

    [ObservableProperty] private bool _frameEnabled;
    [ObservableProperty] private PhotoFrame? _selectedFrame;
    [ObservableProperty] private double _frameThickness = 4;
    [ObservableProperty] private double _frameBottom;
    [ObservableProperty] private string _frameColorHex = "#FFFFFF";
    [ObservableProperty] private int _frameAspectIndex;
    [ObservableProperty] private string _frameName = "";

    public bool FrameColorInvalid => !HexColorInput.TryParse(FrameColorHex, out _);
    public string FrameThicknessText => $"{FrameThickness:0.#}%";
    public string FrameBottomText => $"{FrameBottom:0.#}%";
    public bool CanDeleteFrame => SelectedFrame is { IsBuiltIn: false };

    private void LoadFrames()
    {
        var keep = SelectedFrame?.Id;
        Frames.Clear();
        foreach (var f in PhotoFrame.BuiltIns) Frames.Add(f);
        foreach (var f in FrameStore.Frames.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)) Frames.Add(f);
        _applyingFrame = true;
        try { SelectedFrame = Frames.FirstOrDefault(f => f.Id == keep); }
        finally { _applyingFrame = false; }
        OnPropertyChanged(nameof(CanDeleteFrame));
    }

    // Id and Name stay empty so identical settings compare equal in undo history.
    private PhotoFrame? CurrentFrame(bool ignoreEnabled = false)
    {
        if (!FrameEnabled && !ignoreEnabled) return null;
        if (HexColorInput.TryParse(FrameColorHex, out _)) _validColorHex = FrameColorHex.Trim().StartsWith('#') ? FrameColorHex.Trim() : "#" + FrameColorHex.Trim();
        return new PhotoFrame
        {
            ThicknessPercent = (float)FrameThickness, BottomExtraPercent = (float)FrameBottom, ColorHex = _validColorHex,
            Aspect = PhotoFrame.AspectChoices[Math.Clamp(FrameAspectIndex, 0, PhotoFrame.AspectChoices.Length - 1)].Ratio
        }.Normalized();
    }

    private void FrameChanged(bool commit)
    {
        OnPropertyChanged(nameof(FrameColorInvalid));
        OnPropertyChanged(nameof(FrameThicknessText)); OnPropertyChanged(nameof(FrameBottomText));
        if (_restoring || _applyingFrame) { ScheduleRender(); return; }
        if (commit) CommitNow(); else CommitSoon();
        ScheduleRender();
    }

    partial void OnFrameEnabledChanged(bool value) => FrameChanged(true);
    partial void OnFrameThicknessChanged(double value) { SelectedFrameDetach(); FrameChanged(false); }
    partial void OnFrameBottomChanged(double value) { SelectedFrameDetach(); FrameChanged(false); }
    partial void OnFrameColorHexChanged(string value) { SelectedFrameDetach(); FrameChanged(false); }
    partial void OnFrameAspectIndexChanged(int value) { SelectedFrameDetach(); FrameChanged(true); }

    // A changed control no longer matches the chosen frame.
    private void SelectedFrameDetach()
    {
        if (_restoring || _applyingFrame || SelectedFrame == null) return;
        _applyingFrame = true;
        try { SelectedFrame = null; } finally { _applyingFrame = false; }
        OnPropertyChanged(nameof(CanDeleteFrame));
    }

    partial void OnSelectedFrameChanged(PhotoFrame? value)
    {
        OnPropertyChanged(nameof(CanDeleteFrame));
        if (value == null || _applyingFrame) return;
        _applyingFrame = true;
        try
        {
            FrameThickness = value.ThicknessPercent;
            FrameBottom = value.BottomExtraPercent;
            FrameColorHex = value.ColorHex;
            FrameAspectIndex = Math.Max(0, Array.FindIndex(PhotoFrame.AspectChoices, a => a.Ratio == value.Aspect));
            FrameName = value.IsBuiltIn ? "" : value.Name;
        }
        finally { _applyingFrame = false; }
        FrameEnabled = true; // choosing a frame turns the layer on (commits and re-renders)
        FrameChanged(true);
    }

    [RelayCommand]
    private void SetFrameColor(string hex) => FrameColorHex = hex;

    [RelayCommand]
    private void SaveFrame()
    {
        if (CurrentFrame(ignoreEnabled: true) is not { } spec) return;
        var saved = FrameStore.Add(FrameName, spec);
        LoadFrames();
        _applyingFrame = true;
        try { SelectedFrame = Frames.FirstOrDefault(f => f.Id == saved.Id); }
        finally { _applyingFrame = false; }
        OnPropertyChanged(nameof(CanDeleteFrame));
    }

    [RelayCommand]
    private void DeleteFrame()
    {
        if (SelectedFrame is not { IsBuiltIn: false } f) return;
        FrameStore.Delete(f.Id);
        _applyingFrame = true;
        try { SelectedFrame = null; } finally { _applyingFrame = false; }
        LoadFrames();
    }
}
