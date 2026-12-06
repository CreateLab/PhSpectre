using System;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Avalonia.Models;
using PhSpectre.Services;

namespace PhSpectre.Avalonia.ViewModels;

public partial class MainWindowViewModel
{
    private PhotoMarkStore? _marks;
    private PhotoMarkStore Marks => _marks ??= new PhotoMarkStore(Path.Combine(ProcessViewModel.LibraryRoot, "marks.json"));

    [ObservableProperty] private int _filterIndex;

    public int RatingIndex
    {
        get => SelectedFile?.Rating ?? 0;
        set { if (SelectedFile is { } f && f.Rating != value) f.Rating = Math.Clamp(value, 0, PhotoMark.MaxRating); }
    }

    public int FlagIndex
    {
        get => SelectedFile?.Flag ?? 0;
        set { if (SelectedFile is { } f && f.Flag != value) f.Flag = Math.Clamp(value, 0, 2); }
    }

    public bool HasSelectedPhoto => SelectedFile != null;
    public bool IsFiltering => FilterIndex != 0;

    partial void OnFilterIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsFiltering));
        ApplyFilter();
    }

    private void SelectionMarksChanged()
    {
        OnPropertyChanged(nameof(RatingIndex)); OnPropertyChanged(nameof(FlagIndex)); OnPropertyChanged(nameof(HasSelectedPhoto));
    }

    private bool Matches(FileEntry f) => FilterIndex switch
    {
        1 => f.Flag == 1,
        2 => f.Rating >= 3,
        3 => f.Flag != 2,
        _ => true,
    };

    private void ApplyFilter()
    {
        foreach (var f in Files) f.IsShown = Matches(f) || f == SelectedFile;
        if (SelectedFile == null && Files.FirstOrDefault(f => f.IsShown) is { } first) SelectedFile = first;
        OnPropertyChanged(nameof(PhotosHeaderText));
        Settings.Process.RefreshPhotoCount();
    }

    private void LoadMarks(FileEntry entry)
    {
        var mark = Marks.Get(entry.FullPath);
        entry.Rating = mark.Rating;
        entry.Flag = mark.Flag;
    }

    private void MarksChanged(FileEntry entry)
    {
        Marks.Set(entry.FullPath, new PhotoMark(entry.Rating, entry.Flag));
        if (entry == SelectedFile) { OnPropertyChanged(nameof(RatingIndex)); OnPropertyChanged(nameof(FlagIndex)); }
        if (FilterIndex != 0) ApplyFilter();
    }

    [RelayCommand]
    private void SetRating(string? value)
    {
        if (SelectedFile != null && int.TryParse(value, out var stars)) RatingIndex = stars;
    }

    [RelayCommand]
    private void TogglePick() { if (SelectedFile is { } f) f.Flag = f.Flag == 1 ? 0 : 1; }

    [RelayCommand]
    private void ToggleReject() { if (SelectedFile is { } f) f.Flag = f.Flag == 2 ? 0 : 2; }

    private System.Collections.Generic.List<FileEntry> ShownFiles() => Files.Where(f => f.IsShown).ToList();
}
