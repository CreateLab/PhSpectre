using System.Collections.Generic;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PhSpectre.Localization;
using PhSpectre.Rendering;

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

    [ObservableProperty] private bool _isShown = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRating), nameof(StarsText))]
    private int _rating;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPick), nameof(IsReject))]
    private int _flag;

    public bool HasRating => Rating > 0;
    public string StarsText => new('★', Rating);
    public bool IsPick => Flag == 1;
    public bool IsReject => Flag == 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuality), nameof(QualityText), nameof(QualityDetails))]
    private QualityScore? _quality;

    public bool HasQuality => Quality != null;

    public string QualityText => Quality?.Total.ToString() ?? "";

    public string QualityDetails
    {
        get
        {
            if (Quality is not { } q) return "";
            var lines = new List<string> { Loc.F("Sharpness {0}", q.Sharpness), Loc.F("Exposure {0}", q.Exposure) };
            if (q.Noise is { } noise) lines.Add(Loc.F("Noise {0} (ISO {1})", noise, q.Iso));
            if (q.Tilt is { } tilt) lines.Add(Loc.F("Level {0}", tilt));
            if (q.HasFaces) lines.Add(Loc.T("Judged by the face"));
            return string.Join('\n', lines);
        }
    }

    public FileEntry(string fileName, string fullPath)
    {
        FileName = fileName;
        FullPath = fullPath;
    }
}
