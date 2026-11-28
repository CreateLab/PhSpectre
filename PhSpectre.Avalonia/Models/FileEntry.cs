using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PhSpectre.Avalonia.Models;

public partial class FileEntry : ObservableObject
{
    public string FileName { get; }
    public string FullPath { get; }

    [ObservableProperty] private Bitmap? _thumbnailBitmap;

    [ObservableProperty] private bool _isChecked;

    [ObservableProperty] private bool _isCollageExifSource;

    [ObservableProperty] private bool _isExported;

    [ObservableProperty] private bool _isCurrent;

    public FileEntry(string fileName, string fullPath)
    {
        FileName = fileName;
        FullPath = fullPath;
    }
}
