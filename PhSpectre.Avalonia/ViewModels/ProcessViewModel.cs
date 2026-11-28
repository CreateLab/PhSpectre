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

// A category heading with its tiles.
public sealed record GradeGroup(string Name, IReadOnlyList<GradeItemViewModel> Items);

// One row in the library list.
public partial class GradeItemViewModel : ObservableObject
{
    public GradeEntry Entry { get; }
    public ProcessViewModel Owner { get; }
    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private Bitmap? _thumb;
    public string Name => Entry.Name;
    public string Detail => string.IsNullOrEmpty(Entry.Category) ? "" : Entry.Category;
    public bool CanDelete => !Entry.Bundled;
    public string Badge => Entry.Kind switch { GradeKind.Preset => Loc.T("PRESET"), GradeKind.Lut => "LUT", _ => Loc.T("MINE") };
    public bool CanSaveToFile => Entry.Kind == GradeKind.Look;
    public string FavoriteMenuText => IsFavorite ? Loc.T("Remove from favorites") : Loc.T("Add to favorites");
    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteMenuText));
    public bool HasThumb => Thumb != null;
    partial void OnThumbChanged(Bitmap? value) => OnPropertyChanged(nameof(HasThumb));
    public GradeItemViewModel(GradeEntry e, ProcessViewModel owner) { Entry = e; Owner = owner; _isFavorite = e.Favorite; }
}

// The Edit screen: photo, Look library, adjustments, live preview, undo and export.
public partial class ProcessViewModel : ViewModelBase
{
    private const int PreviewLongSide = 1600;
    private readonly SettingsViewModel _settings;
    private GradeLibrary? _grades;

    public ProcessViewModel(SettingsViewModel settings)
    {
        _settings = settings;
        // The Export tab starts from the saved format.
        ExportFormatIndex = settings.OutputFormat == PhSpectre.Rendering.OutputFormat.Png ? 1 : 0;
        Adjust.Changed += OnAdjustChanged;
    }

    /// <summary>Crop, light, colour and effects of the open photo.</summary>
    public AdjustViewModel Adjust { get; } = new();

    public SettingsViewModel Settings => _settings;

    [RelayCommand] private void OpenPhotos() => _settings.OpenPhotosCommand?.Execute(null);

    /// <summary>Frame type Border on/off: the border is the last layer on the graded photo.</summary>
    public void SetBorder(bool on) => FrameEnabled = on;

    public static string LibraryRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhSpectre", "library");

    // Lazy, so folders are only created when used.
    public GradeLibrary Grades => _grades ??= new GradeLibrary(LibraryRoot, Services.BundledLooks.All);

    [ObservableProperty] private Bitmap? _original;
    [ObservableProperty] private Bitmap? _graded;
    [ObservableProperty] private string _photoName = "";
    [ObservableProperty] private string _errorText = "";
    [ObservableProperty] private bool _showOriginal;
    private string? _loadedPath;
    private Image<Rgb24>? _source; // downscaled, EXIF-oriented working copy

    public bool HasPhoto => Original != null;
    private bool _compareHidden;
    // Phone: hidden while the Adjust sheet covers the stage.
    public bool CompareHidden
    {
        get => _compareHidden;
        set
        {
            if (_compareHidden == value) return;
            _compareHidden = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowCompare));
            OnPropertyChanged(nameof(StageMargin));
        }
    }
    private bool _phoneStage;
    // Phone: no overlays on the photo's corners.
    public bool PhoneStage
    {
        get => _phoneStage;
        set
        {
            if (_phoneStage == value) return;
            _phoneStage = value;
            OnPropertyChanged(); OnPropertyChanged(nameof(StageMargin));
            OnPropertyChanged(nameof(CompareMargin)); OnPropertyChanged(nameof(ShowPhotoName));
            OnPropertyChanged(nameof(HistogramWidth)); OnPropertyChanged(nameof(HistogramHeight));
        }
    }
    // Bottom room only while the compare switch is there.
    public global::Avalonia.Thickness StageMargin => _phoneStage
        ? new(4, 4, 4, _compareHidden ? 4 : 52)
        : new(32, 28, 32, _compareHidden ? 16 : 84);
    public global::Avalonia.Thickness CompareMargin => new(0, 0, 0, _phoneStage ? 3 : 18);
    public bool ShowPhotoName => HasPhoto && !_phoneStage;
    public bool ShowCompare => HasPhoto && !_compareHidden;
    public bool HasError => ErrorText.Length > 0;
    public bool ShowEmpty => !HasPhoto && !HasError;
    public Bitmap? Shown => ShowOriginal || Graded == null ? Original : Graded;
    public string? PhotoPath => _loadedPath;

    partial void OnOriginalChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(ShowCropView)); OnPropertyChanged(nameof(ShowPhotoView));
        OnPropertyChanged(nameof(FilmFrameAuto)); OnPropertyChanged(nameof(FilmFrameWatermark));
        OnPropertyChanged(nameof(HasPhoto)); OnPropertyChanged(nameof(ShowPhotoName));
        OnPropertyChanged(nameof(ShowCompare)); OnPropertyChanged(nameof(ShowEmpty)); OnPropertyChanged(nameof(Shown));
        OnPropertyChanged(nameof(CanExport)); OnPropertyChanged(nameof(CanExportAll));
        ResetHistogram();
    }
    partial void OnGradedChanged(Bitmap? value) { OnPropertyChanged(nameof(Shown)); RaiseHistogram(); }
    partial void OnShowOriginalChanged(bool value)
    {
        OnPropertyChanged(nameof(Shown)); OnPropertyChanged(nameof(CompareIndex)); RaiseHistogram();
        if (IsDetailActive) ScheduleRender();
    }

    public int CompareIndex
    {
        get => ShowOriginal ? 1 : 0;
        set => ShowOriginal = value == 1;
    }
    partial void OnErrorTextChanged(string value) { OnPropertyChanged(nameof(HasError)); OnPropertyChanged(nameof(ShowEmpty)); }

    public void Refresh()
    {
        if (!_libraryBuilt) RefreshLibrary(); else if (Items.Any(i => i.Thumb == null)) ScheduleThumbs();
        if (Frames.Count == 0) LoadFrames();
        if (FilmStyles.Count == 0) LoadFilmStyles();
        var entry = _settings.CurrentPhotoProvider?.Invoke();
        if (entry == null)
        {
            if (_loadedPath != null) ClearPhoto();
            ErrorText = "";
            return;
        }
        if (entry.FullPath == _loadedPath && Original != null) return;
        if (entry.FullPath == _loadingPath) return;
        _ = LoadPhotoAsync(entry.FullPath, entry.FileName);
    }

    private void ClearPhoto()
    {
        CommitNow();
        _photoKey = null;
        ReleaseDetail();
        _source?.Dispose(); _source = null;
        Original = null; Graded = null; _loadedPath = null; PhotoName = ""; _fullSize = (0, 0); UpdateExportSize();
        ResetThumbs();
        PhotoChanged?.Invoke();
        OnPropertyChanged(nameof(PhotoCount)); OnPropertyChanged(nameof(CanExportAll)); OnPropertyChanged(nameof(ExportAllText));
    }

    /// <summary>Raised when the photo on the canvas changes (loaded or cleared).</summary>
    public event Action? PhotoChanged;
    /// <summary>Raised when a preset/LUT is applied, removed, switched on or off.</summary>
    public event Action? LookChanged;

    /// <summary>True when a preset or LUT is actually changing the picture.</summary>
    public bool HasLook => !BuildStack().IsEmpty;

    /// <summary>The Look as a stack, or null when nothing is applied (used by Frame → Card).</summary>
    public GradeStack? LookStack() { var s = BuildStack(); return s.IsEmpty ? null : s; }

    // Cache key of the applied Look.
    public string LookKey => LookStack() == null ? "" :
        $"{_presetEntry?.Id}:{PresetEnabled}:{PresetStrength:0}|{_lutEntry?.Id}:{LutEnabled}:{LutStrength:0}"
        + $"|{_savedEntry?.Id}:{SavedEnabled}:{SavedStrength:0}";

    // One Amount for the selected Look: drives every layer that is on.
    public double Amount
    {
        get => HasSaved ? SavedStrength : HasLut ? LutStrength : HasPreset ? PresetStrength : 100;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (HasPreset) PresetStrength = value;
            if (HasLut) LutStrength = value;
            if (HasSaved) SavedStrength = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AmountText));
        }
    }
    public string AmountText => $"{(int)Math.Round(Amount)}%";

    private string? _loadingPath;
    private async Task LoadPhotoAsync(string path, string fileName)
    {
        _loadingPath = path;
        try
        {
            int fullW = 0, fullH = 0;
            string key = "";
            var img = await Task.Run(() =>
            {
                key = PhotoEditStore.KeyFor(path, fileName);
                // Decode near preview size: JPEG scales in the DCT, much faster on phones.
                var info = Image.Identify(path);
                fullW = info?.Width ?? 0; fullH = info?.Height ?? 0;
                int big = info == null ? 0 : Math.Max(info.Width, info.Height);
                Image<Rgb24> i;
                if (info != null && big > PreviewLongSide)
                {
                    double k0 = (double)PreviewLongSide / big;
                    var opts = new SixLabors.ImageSharp.Formats.DecoderOptions
                    {
                        TargetSize = new Size(Math.Max(1, (int)(info.Width * k0)), Math.Max(1, (int)(info.Height * k0))),
                        Sampler = KnownResamplers.Box,
                    };
                    i = Image.Load<Rgb24>(opts, path);
                }
                else i = Image.Load<Rgb24>(path);
                i.Mutate(x => x.AutoOrient());
                if (fullW > 0 && (i.Width >= i.Height) != (fullW >= fullH)) (fullW, fullH) = (fullH, fullW);
                int longSide = Math.Max(i.Width, i.Height);
                if (longSide > PreviewLongSide)
                {
                    double k = (double)PreviewLongSide / longSide;
                    i.Mutate(x => x.Resize(Math.Max(1, (int)(i.Width * k)), Math.Max(1, (int)(i.Height * k))));
                }
                return i;
            });
            if (_settings.CurrentPhotoProvider?.Invoke()?.FullPath != path) { img.Dispose(); return; }
            CommitNow(); // a slider moved just now still belongs to the previous photo
            ReleaseDetail();
            _source?.Dispose();
            _source = img;
            _photoKey = key;
            _fullSize = (fullW, fullH);
            _loadedPath = path;
            PhotoName = fileName;
            ErrorText = "";
            Original = Services.Bitmaps.From(img);
            Graded = null;
            OpenEdit(Edits.Get(key));
            UpdateExportSize();
            ResetThumbs();
            if (_libraryBuilt) ScheduleThumbs(); else RefreshLibrary();
            ScheduleRender();
            PhotoChanged?.Invoke();
            OnPropertyChanged(nameof(PhotoCount)); OnPropertyChanged(nameof(CanExportAll)); OnPropertyChanged(nameof(ExportAllText));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnknownImageFormatException
                                       or InvalidImageContentException or NotSupportedException)
        {
            ClearPhoto();
            PhotoName = fileName;
            ErrorText = Loc.T("This photo can't be opened for grading.");
        }
        finally { if (_loadingPath == path) _loadingPath = null; }
    }

    public IReadOnlyList<string> CropLabels { get; } = PhotoAdjust.CropChoices.Select(c => Loc.T(c.Label)).ToList();
    public double MaxStraighten => PhotoAdjust.MaxStraighten;
    public double MaxExposure => PhotoAdjust.MaxExposure;
    public double MaxZoom => PhotoAdjust.MaxZoom;

    public bool HasSkinSupport => SkinRetouch.IsAvailable;

    // Sections of the Look tab: Looks, Crop, Light, Color, Effects.
    [ObservableProperty] private int _lookSection;
    public bool LookIsLooks => LookSection == 0;
    public bool LookIsCrop => LookSection == 1;
    public bool LookIsLight => LookSection == 2;
    public bool LookIsColor => LookSection == 3;
    public bool LookIsEffects => LookSection == 4;
    // 0-4 are the Look sections, 5 Frame, 6 Export.
    public int EditSection
    {
        get => _settings.EditTab == 0 ? LookSection : _settings.EditTab + 4;
        set
        {
            if (value < 0) return;
            if (value <= 4) { _settings.EditTab = 0; LookSection = value; }
            else _settings.EditTab = value - 4;
            OnPropertyChanged();
        }
    }
    public void RaiseEditSection()
    {
        OnPropertyChanged(nameof(EditSection));
        DetailStateChanged();
    }

    partial void OnLookSectionChanged(int value)
    {
        OnPropertyChanged(nameof(EditSection));
        OnPropertyChanged(nameof(LookIsLooks)); OnPropertyChanged(nameof(LookIsCrop));
        OnPropertyChanged(nameof(LookIsLight)); OnPropertyChanged(nameof(LookIsColor));
        OnPropertyChanged(nameof(LookIsEffects));
        OnPropertyChanged(nameof(ShowCropView)); RaiseHistogram();
        if (!IsDetailActive) DropDetailPixels();
        RaiseDetailVisibility();
        // Crop moves the photo by transforms; the result is rendered on leaving.
        ScheduleRender();
        LookChanged?.Invoke();
        if (value == 0) ScheduleThumbs();
    }

    /// <summary>The photo before cropping (exposure and Look applied), shown in the Crop section and moved by transforms.</summary>
    [ObservableProperty] private Bitmap? _cropBase;
    public bool ShowCropView => LookIsCrop && HasPhoto && CropBase != null;
    public bool ShowPhotoView => HasPhoto && !ShowCropView && !ShowDetail;
    partial void OnOriginalChanged(Bitmap? oldValue, Bitmap? newValue) => Services.Bitmaps.Retire(oldValue, CropBase);
    partial void OnGradedChanged(Bitmap? oldValue, Bitmap? newValue) => Services.Bitmaps.Retire(oldValue, CropBase, Original);
    partial void OnCropBaseChanged(Bitmap? oldValue, Bitmap? newValue) => Services.Bitmaps.Retire(oldValue, Original, Graded);
    partial void OnCropBaseChanged(Bitmap? value) { OnPropertyChanged(nameof(ShowCropView)); OnPropertyChanged(nameof(ShowPhotoView)); }

    /// <summary>Size of the crop in photo pixels (the shape the crop window has on screen).</summary>
    public (int Width, int Height) CropOutputSize() => _source == null ? (0, 0) : CurrentAdjustSettings().OutputSize(_source.Width, _source.Height);

    // Rebuild the tiles when crop or exposure changed.
    private string _thumbAdjustKey = "";
    private string AdjustKey => ThumbAdjust()?.ToString() ?? "";
    private void SyncThumbsToAdjust()
    {
        if (_source == null || AdjustKey == _thumbAdjustKey) return;
        ResetThumbs();
    }

    private PhotoAdjust CurrentAdjustSettings() => Adjust.Value.Normalized();

    private PhotoAdjust? CurrentAdjust() => CurrentAdjustSettings() is { IsNoOp: false } a ? a : null;

    /// <summary>The adjustment the Card frames are built from (null while nothing is changed).</summary>
    public PhotoAdjust? AdjustForCard() => CurrentAdjust();

    /// <summary>Drag on the canvas: moves the picture under the crop by a fraction of what is on screen.</summary>
    public void PanBy(double fractionX, double fractionY)
    {
        if (_source == null) return;
        var moved = CurrentAdjustSettings() with { PanX = (float)(Adjust.PanX - fractionX), PanY = (float)(Adjust.PanY - fractionY) };
        var (x, y) = moved.ClampedPan(_source.Width, _source.Height);
        if (x == Adjust.Value.PanX && y == Adjust.Value.PanY) return;
        Adjust.Place(x, y);
        AdjustChanged(commit: false, geometry: true, reclamp: false);
    }

    // Pulls the crop back inside the picture after its size or angle changed.
    private void ReclampPan()
    {
        if (_source == null || (Adjust.PanX == 0 && Adjust.PanY == 0)) return;
        var (x, y) = CurrentAdjustSettings().ClampedPan(_source.Width, _source.Height);
        if (Math.Abs(x - Adjust.PanX) < 1e-4 && Math.Abs(y - Adjust.PanY) < 1e-4) return;
        Adjust.Place(x, y);
    }

    private (int Width, int Height) _fullSize;

    // The Original size in Export is the full-resolution photo after crop and straighten.
    private void UpdateExportSize()
    {
        var (w, h) = _fullSize.Width > 0 ? CurrentAdjustSettings().OutputSize(_fullSize.Width, _fullSize.Height) : (0, 0);
        _settings.SourceWidth = w; _settings.SourceHeight = h;
    }

    private void OnAdjustChanged(AdjustChange change) => AdjustChanged(change.Commit, change.Geometry);

    private void AdjustChanged(bool commit, bool geometry = true, bool reclamp = true)
    {
        if (geometry) UpdateExportSize();
        if (!_restoring && reclamp) ReclampPan();
        OnPropertyChanged(nameof(SuggestedExportName)); OnPropertyChanged(nameof(CanSaveLook));
        // In Crop nothing is re-rendered until the section is left.
        bool live = geometry && LookIsCrop;
        if (!live) LookChanged?.Invoke(); // Card frames are built from the adjusted photo too
        if (_restoring) { if (!live) ScheduleRender(); return; }
        if (commit) CommitNow(); else CommitSoon();
        if (!live) ScheduleRender();
    }

}
