using PhSpectre.Localization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using global::Avalonia.Media.Imaging;
using PhSpectre.ColorGrading;
using PhSpectre.Rendering;
using PhSpectre.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Avalonia.ViewModels;

public sealed record GradeGroup(string Name, IReadOnlyList<GradeItemViewModel> Items);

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

public partial class ProcessViewModel : ViewModelBase
{
    private const int PreviewLongSide = 1600;
    private readonly SettingsViewModel _settings;
    private GradeLibrary? _grades;

    public ProcessViewModel(SettingsViewModel settings)
    {
        _settings = settings;
        ExportFormatIndex = settings.OutputFormat == PhSpectre.Rendering.OutputFormat.Png ? 1 : 0;
        Adjust.Changed += OnAdjustChanged;
        Adjust.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AdjustViewModel.ColorIsCurves)) RaiseCurveOverlay(); };
        Adjust.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AdjustViewModel.ColorIsBasic) && !Adjust.ColorIsBasic) StopPicking(); };
    }

    public AdjustViewModel Adjust { get; } = new();

    public SettingsViewModel Settings => _settings;

    [RelayCommand] private void OpenPhotos() => _settings.OpenPhotosCommand?.Execute(null);

    public void SetBorder(bool on) => FrameEnabled = on;

    public static string LibraryRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhSpectre", "library");

    public GradeLibrary Grades => _grades ??= new GradeLibrary(LibraryRoot, Services.BundledLooks.All);

    [ObservableProperty] private Bitmap? _original;
    [ObservableProperty] private Bitmap? _graded;
    [ObservableProperty] private string _photoName = "";
    [ObservableProperty] private string _errorText = "";
    [ObservableProperty] private bool _showOriginal;
    private string? _loadedPath;
    private Image<Rgb24>? _source;

    public bool HasPhoto => Original != null;
    private bool _compareHidden;
    public bool CompareHidden
    {
        get => _compareHidden;
        set
        {
            if (_compareHidden == value) return;
            _compareHidden = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowCompare)); OnPropertyChanged(nameof(ShowComparePill));
            OnPropertyChanged(nameof(StageMargin)); RaiseCurveOverlay();
            if (LookIsMasks) ScheduleRender();
        }
    }
    private bool _phoneStage;
    public bool PhoneStage
    {
        get => _phoneStage;
        set
        {
            if (_phoneStage == value) return;
            _phoneStage = value;
            OnPropertyChanged(); OnPropertyChanged(nameof(StageMargin));
            OnPropertyChanged(nameof(CompareMargin)); OnPropertyChanged(nameof(ShowPhotoName)); OnPropertyChanged(nameof(ShowComparePill));
            OnPropertyChanged(nameof(HistogramWidth)); OnPropertyChanged(nameof(HistogramHeight));
            RaiseCurveOverlay();
        }
    }
    public global::Avalonia.Thickness StageMargin => _phoneStage
        ? new(4, 4, 4, _compareHidden ? 4 : 52)
        : new(12, 12, 12, RailOpen || _compareHidden ? 12 : 56);
    public global::Avalonia.Thickness CompareMargin => new(0, 0, 0, _phoneStage ? 3 : 10);
    public bool ShowPhotoName => HasPhoto && !_phoneStage;
    // CompareHidden is true exactly while the phone sheet is open.
    public bool ShowCurveOverlay => _phoneStage && _compareHidden && HasPhoto && _settings.EditIsLook && LookIsColor && Adjust.ColorIsCurves;
    private void RaiseCurveOverlay() => OnPropertyChanged(nameof(ShowCurveOverlay));
    [ObservableProperty] private bool _railOpen = true;
    partial void OnRailOpenChanged(bool value) { OnPropertyChanged(nameof(ShowComparePill)); OnPropertyChanged(nameof(StageMargin)); }
    [RelayCommand] private void ToggleRail() => RailOpen = !RailOpen;
    public bool ShowCompare => HasPhoto && !_compareHidden;
    public bool ShowComparePill => ShowCompare && (_phoneStage || !RailOpen);
    public bool HasError => ErrorText.Length > 0;
    public bool ShowEmpty => !HasPhoto && !HasError;
    public Bitmap? Shown => ShowOriginal || Graded == null ? Original : Graded;

    partial void OnOriginalChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(ShowCropView)); OnPropertyChanged(nameof(ShowPhotoView));
        OnPropertyChanged(nameof(FilmFrameAuto)); OnPropertyChanged(nameof(FilmFrameWatermark));
        OnPropertyChanged(nameof(HasPhoto)); OnPropertyChanged(nameof(ShowPhotoName));
        OnPropertyChanged(nameof(ShowCompare)); OnPropertyChanged(nameof(ShowEmpty)); OnPropertyChanged(nameof(Shown));
        OnPropertyChanged(nameof(CanExport)); OnPropertyChanged(nameof(CanExportAll));
        RaiseCurveOverlay();
        ResetHistogram();
        ResetSpectrum();
    }
    partial void OnGradedChanged(Bitmap? value) { OnPropertyChanged(nameof(Shown)); RaiseHistogram(); RaiseSplit(); }
    partial void OnShowOriginalChanged(bool value)
    {
        OnPropertyChanged(nameof(Shown)); OnPropertyChanged(nameof(CompareIndex)); RaiseHistogram(); RaiseSplit();
        OnPropertyChanged(nameof(PickShown));
        TrackSettings();
        KeepPlaceOnCompare();
    }

    public int CompareIndex
    {
        get => ShowOriginal ? 2 : SplitView ? 1 : 0;
        set
        {
            if (value < 0) return;
            if (value != 2) SplitView = value == 1;
            ShowOriginal = value == 2;
            OnPropertyChanged();
        }
    }
    partial void OnErrorTextChanged(string value) { OnPropertyChanged(nameof(HasError)); OnPropertyChanged(nameof(ShowEmpty)); }

    public void Refresh()
    {
        var entry = _settings.CurrentPhotoProvider?.Invoke();
        if (entry == null)
        {
            if (_loadedPath != null) ClearPhoto();
            ErrorText = "";
            return;
        }
        if (!_libraryBuilt) RefreshLibrary(); else if (Items.Any(i => i.Thumb == null)) ScheduleThumbs();
        if (Frames.Count == 0) LoadFrames();
        if (FilmStyles.Count == 0) LoadFilmStyles();
        if (entry.FullPath == _loadedPath && Original != null) return;
        if (entry.FullPath == _loadingPath) return;
        _ = LoadPhotoAsync(entry.FullPath, entry.FileName);
    }

    private void ClearPhoto()
    {
        CommitNow();
        _photoKey = null;
        Adjust.Available = null;
        RefreshSnapshots();
        ResetView();
        ForgetMaskSources();
        Masks.Load(null);
        _source?.Dispose(); _source = null;
        Original = null; Graded = null; _loadedPath = null; PhotoName = ""; _fullSize = (0, 0); UpdateExportSize();
        ResetThumbs();
        PhotoChanged?.Invoke();
        OnPropertyChanged(nameof(PhotoCount)); OnPropertyChanged(nameof(CanExportAll)); OnPropertyChanged(nameof(ExportAllText));
    }

    public event Action? PhotoChanged;
    public event Action? LookChanged;

    public bool HasLook => !BuildStack().IsEmpty;

    public GradeStack? LookStack() { var s = BuildStack(); return s.IsEmpty ? null : s; }

    public string LookKey => LookStack() == null ? "" :
        $"{_presetEntry?.Id}:{PresetEnabled}:{PresetStrength:0}|{_lutEntry?.Id}:{LutEnabled}:{LutStrength:0}"
        + $"|{_savedEntry?.Id}:{SavedEnabled}:{SavedStrength:0}";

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
            LensProfile? lensProfile = null;
            var img = await Task.Run(() =>
            {
                key = PhotoEditStore.KeyFor(path, fileName);
                if (LensShot.Read(path) is { } shot) lensProfile = LensDatabase.Shared?.Find(shot);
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
            CommitNow();
            ResetView();
            ForgetMaskSources();
            _source?.Dispose();
            _source = img;
            _photoKey = key;
            _fullSize = (fullW, fullH);
            _loadedPath = path;
            PhotoName = fileName;
            ErrorText = "";
            StraightenStatus = "";
            PickStatus = "";
            Original = Services.Bitmaps.From(img);
            Graded = null;
            Adjust.Available = lensProfile;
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

    [ObservableProperty] private int _lookSection;
    public bool LookIsLooks => LookSection == 0;
    public bool LookIsCrop => LookSection == 1;
    public bool LookIsLight => LookSection == 2;
    public bool LookIsColor => LookSection == 3;
    public bool LookIsEffects => LookSection == 4;
    public bool LookIsPortrait => LookSection == 5;
    public bool LookIsMasks => LookSection == 6;
    public bool LookIsReview => LookSection == 7;
    public int EditSection
    {
        get => _settings.EditTab == 0 ? LookSection : _settings.EditTab + 7;
        set
        {
            if (value < 0) return;
            if (value <= 7) { _settings.EditTab = 0; LookSection = value; }
            else _settings.EditTab = value - 7;
            OnPropertyChanged();
        }
    }
    public void RaiseEditSection()
    {
        OnPropertyChanged(nameof(EditSection));
        RaiseCurveOverlay();
        ScheduleRender();
    }

    partial void OnLookSectionChanged(int value)
    {
        OnPropertyChanged(nameof(EditSection));
        OnPropertyChanged(nameof(LookIsLooks)); OnPropertyChanged(nameof(LookIsCrop));
        OnPropertyChanged(nameof(LookIsLight)); OnPropertyChanged(nameof(LookIsColor));
        OnPropertyChanged(nameof(LookIsEffects)); OnPropertyChanged(nameof(LookIsPortrait));
        OnPropertyChanged(nameof(LookIsMasks)); OnPropertyChanged(nameof(LookIsReview));
        Masks.Compact = false;
        StopPicking();
        if (LookIsMasks) Masks.Refresh(); else MaskTint = null;
        OnPropertyChanged(nameof(ShowCropView)); RaiseHistogram();
        OnPropertyChanged(nameof(ShowPhotoView));
        RaiseCurveOverlay();
        if (LookIsCrop) FitView();
        ScheduleRender();
        LookChanged?.Invoke();
        if (value == 0) ScheduleThumbs();
        if (LookIsEffects) _ = CheckAiDenoiseAsync();
    }

    [ObservableProperty] private Bitmap? _cropBase;
    public bool ShowCropView => LookIsCrop && HasPhoto && CropBase != null;
    public bool ShowPhotoView => HasPhoto && !ShowCropView;
    partial void OnOriginalChanged(Bitmap? oldValue, Bitmap? newValue) => Services.Bitmaps.Retire(oldValue, CropBase);
    partial void OnGradedChanged(Bitmap? oldValue, Bitmap? newValue) => Services.Bitmaps.Retire(oldValue, CropBase, Original);
    partial void OnCropBaseChanged(Bitmap? oldValue, Bitmap? newValue) => Services.Bitmaps.Retire(oldValue, Original, Graded);
    partial void OnCropBaseChanged(Bitmap? value) { OnPropertyChanged(nameof(ShowCropView)); OnPropertyChanged(nameof(ShowPhotoView)); OnPropertyChanged(nameof(ShowZoom)); }

    public (int Width, int Height) CropOutputSize() => _source == null ? (0, 0) : CurrentAdjustSettings().OutputSize(_source.Width, _source.Height);

    private string _thumbAdjustKey = "";
    private string AdjustKey => ThumbAdjust()?.ToString() ?? "";
    private void SyncThumbsToAdjust()
    {
        if (_source == null || AdjustKey == _thumbAdjustKey) return;
        ResetThumbs();
    }

    private PhotoAdjust CurrentAdjustSettings() => Adjust.Value.Normalized();

    private PhotoAdjust? CurrentAdjust() => CurrentAdjustSettings() is { IsNoOp: false } a ? a : null;

    public PhotoAdjust? AdjustForCard() => CurrentAdjust();

    public void PanBy(double fractionX, double fractionY)
    {
        if (_source == null) return;
        if (Adjust.Value.FlipHorizontal) fractionX = -fractionX;
        if (Adjust.Value.FlipVertical) fractionY = -fractionY;
        var moved = CurrentAdjustSettings() with { PanX = (float)(Adjust.PanX - fractionX), PanY = (float)(Adjust.PanY - fractionY) };
        var (x, y) = moved.ClampedPan(_source.Width, _source.Height);
        if (x == Adjust.Value.PanX && y == Adjust.Value.PanY) return;
        Adjust.Place(x, y);
        AdjustChanged(commit: false, geometry: true, reclamp: false);
    }

    private void ReclampPan()
    {
        if (_source == null || (Adjust.PanX == 0 && Adjust.PanY == 0)) return;
        var (x, y) = CurrentAdjustSettings().ClampedPan(_source.Width, _source.Height);
        if (Math.Abs(x - Adjust.PanX) < 1e-4 && Math.Abs(y - Adjust.PanY) < 1e-4) return;
        Adjust.Place(x, y);
    }

    private (int Width, int Height) _fullSize;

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
        bool live = geometry && LookIsCrop;
        if (!live) LookChanged?.Invoke();
        // The crop view lays rotation, zoom and pan over CropBase itself; anything baked into CropBase needs a new render.
        bool render = !live || CropBaseAdjust() != _cropBaked;
        if (_restoring) { if (render) ScheduleRender(); return; }
        if (commit) CommitNow(); else CommitSoon();
        if (render)
        {
            if (live) StartCropDraft();
            ScheduleRender();
        }
    }

}
