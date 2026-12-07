using PhSpectre.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using PhSpectre.Avalonia.Models;
using PhSpectre.Avalonia.Services;
using PhSpectre.Models;
using PhSpectre.Recipes;
using PhSpectre.Rendering;
using PhSpectre.Services;
using SixLabors.ImageSharp;

namespace PhSpectre.Avalonia.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    public SettingsViewModel Settings { get; } = new();

    [ObservableProperty] private Bitmap? _originalBitmap;
    [ObservableProperty] private Bitmap? _paletteBitmap;
    [ObservableProperty] private bool    _isGenerating;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string? _errorDetails;
    [ObservableProperty] private string? _fileInfoText;
    [ObservableProperty] private string? _outputSizeText;
    [ObservableProperty] private bool    _isSettingsOpen;
    [ObservableProperty] private bool    _isSaved;
    [ObservableProperty] private bool    _isRegenerateAvailable;

    [ObservableProperty] private bool _isCollageMode;
    [ObservableProperty] private ObservableCollection<FileEntry> _collageItems = [];

    [ObservableProperty] private ObservableCollection<FileEntry> _recentPhotos = [];
    private const int MaxRecentPhotos = 8;
    public bool HasRecentPhotos => RecentPhotos.Count > 0;

    [ObservableProperty] private Bitmap? _collagePreviewBitmap;
    public Bitmap? DisplayedCollageBitmap => PaletteBitmap ?? CollagePreviewBitmap;

    [ObservableProperty] private bool _isComparingToOriginal;
    public Bitmap? DisplayedResultBitmap =>
        IsComparingToOriginal && !IsCollageMode && OriginalBitmap != null ? OriginalBitmap : DisplayedCollageBitmap;
    public bool CanCompareToOriginal => !IsCollageMode && OriginalBitmap != null;

    partial void OnIsComparingToOriginalChanged(bool value) { OnPropertyChanged(nameof(DisplayedResultBitmap)); OnPropertyChanged(nameof(CompareIndex)); }

    [RelayCommand]
    private void ToggleCompareToOriginal() => IsComparingToOriginal = !IsComparingToOriginal;

    public string RegenerateButtonLabel => IsCollageMode && PaletteBitmap == null ? Loc.T("Generate") : Loc.T("Regenerate");

    public Func<Task<(Stream Stream, string FileName)?>>?              PickImageAsync  { get; set; }
    public Func<Task<IReadOnlyList<(Stream Stream, string FileName)>>>? PickImagesAsync { get; set; }
    public Func<Task<IReadOnlyList<(Stream Stream, string FileName)>>>? PickStackFramesAsync { get; set; }
    public Func<string, string, Task<bool>>?                            SavePngAsync    { get; set; }

    private string?                  _lastFileName;
    private readonly CardRenderController _cards = new();

    private string? _currentSourcePath;
    private string? _collageExifSourcePath;
    private bool     _suspendTrayNotifications;

    private bool _isSyncingCollageMode;
    private bool _collageSyncPending;

    public MainViewModel()
    {
        PhotoTempFiles.CleanEarlierRuns();
        Settings.SelectedPhotoCount = 0;
        Settings.Process.PhoneStage = true;

        _recentPhotos.CollectionChanged += (_, _) =>
        {
            RaiseShellTextsChanged();
            OnPropertyChanged(nameof(HasRecentPhotos));
            OnPropertyChanged(nameof(ShowEmptyBrowserGrid));
            OnPropertyChanged(nameof(ShowEmptyDashedPlaceholder));
            OnPropertyChanged(nameof(ShowRecentStrip));
            OnPropertyChanged(nameof(ShowFullWidthStartButtons));
            OnPropertyChanged(nameof(ShowCompactActionBar));
            OnPropertyChanged(nameof(ShowFilmstrip));
        };

        Settings.PropertyChanged += OnSettingsPropertyChanged;
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SettingsViewModel.ShowCardBody) or nameof(SettingsViewModel.IsEditMode)) OnPropertyChanged(nameof(ShowTabletExport));
            if (e.PropertyName == nameof(SettingsViewModel.ShowTopModes)) { OnPropertyChanged(nameof(ShowWideTopModes)); OnPropertyChanged(nameof(ShowPhoneTopModes)); }
        };
        SettingsStorage.Apply(Settings, SettingsStorage.Load());
        if (IsCollageExportMode) Settings.ExportMode = ExportModeRules.ClosestValidMode(Settings.ExportMode, 1);
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != null && SettingsStorage.IsPersistedProperty(e.PropertyName))
                SettingsStorage.Save(SettingsStorage.Capture(Settings));
        };
        Settings.PhotosProvider = () => RecentPhotos;
        Settings.CurrentPhotoProvider = () => RecentPhotos.FirstOrDefault(r => r.IsCurrent);
        Settings.SelectPhotoAction = f => SelectRecentPhotoCommand.Execute(f);
        Settings.OpenPhotosCommand = PickPhotoCommand;
        Settings.CardSaveCommand = SavePngCommand;
        Settings.CardSaveAllCommand = new AsyncRelayCommand(SaveAllCardsAsync);

        _collageItems.CollectionChanged += (_, _) =>
        {
            if (!_suspendTrayNotifications) OnCollageTrayChanged();
        };
    }

    [ObservableProperty] private bool _isWide;
    public bool ShowTabletExport => IsWide && (Settings.ShowCardBody || Settings.IsEditMode);
    [ObservableProperty] private bool _isSheetOpen;

    public bool IsPhone   => !IsWide;
    public bool ShowWideTopModes => IsWide && Settings.ShowTopModes;
    public bool ShowPhoneTopModes => IsPhone && Settings.ShowTopModes;
    public bool ShowSheet => IsSheetOpen && !IsWide;
    private void SyncSheetState()
    {
        OnPropertyChanged(nameof(ShowSheet)); OnPropertyChanged(nameof(ShowFilmstrip)); OnPropertyChanged(nameof(ShowPhoneActions));
        Settings.Process.CompareHidden = ShowSheet;
    }
    public bool ShowFilmstrip => !IsCollageMode && !ShowSheet && (IsWide || RecentPhotos.Count != 1);
    public bool ShowPhoneActions => IsPhone && !IsSheetOpen;
    public global::Avalonia.Thickness CardStageMargin => IsPhone ? new(6, 6, 6, 52) : new(16, 16, 16, 64);

    partial void OnIsWideChanged(bool value)
    {
        OnPropertyChanged(nameof(IsPhone));
        OnPropertyChanged(nameof(ShowWideTopModes));
        OnPropertyChanged(nameof(ShowPhoneTopModes));
        OnPropertyChanged(nameof(CardStageMargin));
        Settings.Process.PhoneStage = !value;
        OnPropertyChanged(nameof(ShowTabletExport));
        SyncSheetState();
    }
    partial void OnIsSheetOpenChanged(bool value)
    {
        if (!value) Settings.Process.Masks.Compact = false;
        SyncSheetState();
    }

    [RelayCommand]
    private void OpenAdjust()
    {
        Settings.ActiveTab = InspectorTab.Style;
        IsSheetOpen = true;
    }

    [RelayCommand]
    private void OpenExport()
    {
        if (Settings.IsEditMode) Settings.EditTab = 2;
        else Settings.ActiveTab = InspectorTab.Export;
        IsSheetOpen = true;
    }

    [RelayCommand]
    private void CloseSheet() => IsSheetOpen = false;

    public bool GoBack()
    {
        if (Settings.IsSettingsOpen) { Settings.IsSettingsOpen = false; return true; }
        if (Settings.CloseCameraOverlay()) return true;
        if (ShowSheet && Settings.IsEditMode && Settings.Process.Masks.Compact) { Settings.Process.Masks.Compact = false; return true; }
        if (ShowSheet) { IsSheetOpen = false; return true; }
        if (Settings.IsEditMode && Settings.Process.IsZoomed) { Settings.Process.FitView(); return true; }
        if (Settings.TopModeIndex != 0) { Settings.TopModeSelection = 0; return true; }
        return false;
    }

    public int CompareIndex
    {
        get => IsComparingToOriginal ? 1 : 0;
        set => IsComparingToOriginal = value == 1;
    }
    public bool CanCompare => CanCompareToOriginal;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    [RelayCommand]
    private void DismissError() => ErrorMessage = null;

    [RelayCommand]
    private void RetryRender()
    {
        if (IsCollageMode) _ = GenerateCollagePaletteAsync();
        else _ = RenderCurrentAsync(keepPrevious: true);
    }

    public string PhotosHeaderText => IsCollageMode
        ? Loc.N(CollageItems.Count, "{0} PHOTO", "{0} PHOTOS")
        : Loc.N(RecentPhotos.Count, "{0} PHOTO", "{0} PHOTOS");

    public string SuggestedNameText => IsCollageMode
        ? SuggestedFileName.BuildCollage(Settings.FileExtension)
        : SuggestedFileName.Build(_lastFileName, Settings.ExportMode, Settings.FileExtension);

    private void RaiseShellTextsChanged()
    {
        OnPropertyChanged(nameof(PhotosHeaderText));
        OnPropertyChanged(nameof(SuggestedNameText));
        OnPropertyChanged(nameof(EmptyStageText));
    }

    private void OnCollageTrayChanged()
    {
        RaiseShellTextsChanged();
        for (int i = 0; i < CollageItems.Count; i++)
            CollageItems[i].IsCollageExifSource = i == 0;

        RegenerateCommand.NotifyCanExecuteChanged();
        if (!IsCollageMode) return;

        Settings.SelectedPhotoCount = Math.Max(CollageItems.Count, 2);

        var newExifSource = CollageItems.Count > 0 ? CollageItems[0].FullPath : null;
        if (newExifSource != _collageExifSourcePath)
        {
            _collageExifSourcePath = newExifSource;
            Settings.LoadMetadataFields(
                newExifSource != null ? PaletteImageRenderer.ReadMetadata(newExifSource) : null,
                newExifSource != null ? RecipeReader.Read(newExifSource) : null);
        }

        PaletteBitmap  = null;
        _cards.Forget();
        OutputSizeText = null;
        SavePngCommand.NotifyCanExecuteChanged();

        if (CollageItems.Count == 0)
        {
            CollagePreviewBitmap = null;
            FileInfoText = null;
            IsRegenerateAvailable = false;
        }
        else
        {
            FileInfoText = Loc.N(CollageItems.Count, "Collage · {0} photo", "Collage · {0} photos");
            IsRegenerateAvailable = true;
            _ = RenderCollagePreviewAsync();
        }
    }

    private bool HasActiveContent => IsCollageMode ? CollageItems.Count > 0 : _currentSourcePath != null;

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SettingsViewModel.ExportMode) or nameof(SettingsViewModel.OutputFormat))
            OnPropertyChanged(nameof(SaveButtonText));
        if (e.PropertyName is nameof(SettingsViewModel.ExportMode) or nameof(SettingsViewModel.OutputFormat))
            OnPropertyChanged(nameof(SuggestedNameText));

        if (e.PropertyName == nameof(SettingsViewModel.ExportMode))
        {
            OnPropertyChanged(nameof(IsCollageExportMode));
            OnPropertyChanged(nameof(MainPhotoButtonLabel));
            _ = SyncCollageModeWithExportModeAsync();
            return;
        }

        if (SettingsViewModel.IsUiOnlyProperty(e.PropertyName)) return;
        if (!HasActiveContent || Settings.IsBulkLoading) return;

        if (IsCollageMode)
        {
            if (e.PropertyName == nameof(SettingsViewModel.ShowCardBody)) return;
            ErrorMessage = null;
            if (!IsGenerating) IsRegenerateAvailable = true;
            return;
        }

        if (!Settings.ShowCardBody) return;
        ScheduleLiveRender();
    }

    private const int LiveRenderDebounceMs = 300;

    private bool IsPreviewCurrent(string path) => PaletteBitmap != null && _cards.IsSingleCurrent(path, Settings);
    private CancellationTokenSource? _liveDebounceCts;

    private async void ScheduleLiveRender()
    {
        _liveDebounceCts?.Cancel();
        var cts = _liveDebounceCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(LiveRenderDebounceMs, cts.Token);
        }
        catch (OperationCanceledException) { return; }

        if (cts.IsCancellationRequested || IsCollageMode || _currentSourcePath == null) return;
        if (IsPreviewCurrent(_currentSourcePath)) return;
        await RenderCurrentAsync(keepPrevious: true);
    }

    public bool ShowUpdatingPill         => IsGenerating && PaletteBitmap != null && !IsCollageMode;
    public bool ShowRegenerate => IsCollageMode && IsRegenerateAvailable;
    public bool ShowPill => ShowUpdatingPill || CanCompare || ShowRegenerate;
    public bool ShowGeneratingIndicator  => IsGenerating && !ShowUpdatingPill;
    public double ResultPreviewOpacity   => ShowUpdatingPill ? 0.4 : 1.0;

    private void RaiseUpdatingStateChanged()
    {
        OnPropertyChanged(nameof(ShowUpdatingPill)); OnPropertyChanged(nameof(ShowPill));
        OnPropertyChanged(nameof(ShowGeneratingIndicator));
        OnPropertyChanged(nameof(ResultPreviewOpacity));
    }

    private bool CanRegenerate() => IsRegenerateAvailable && HasActiveContent && !IsGenerating;

    [RelayCommand(CanExecute = nameof(CanRegenerate))]
    private async Task Regenerate()
    {
        if (IsCollageMode)
            await GenerateCollagePaletteAsync();
        else
            await RenderCurrentAsync();
        IsRegenerateAvailable = false;
    }

    private int MaxWorkingDimension => Settings.WorkingMaxDimension;

    public bool ShowPlaceholder => !IsGenerating && DisplayedCollageBitmap == null && string.IsNullOrEmpty(ErrorMessage);
    public bool HasResult       => DisplayedCollageBitmap != null;

    public bool ShowEmptyBrowserGrid       => ShowPlaceholder && HasRecentPhotos && !IsCollageMode;
    public bool ShowEmptyDashedPlaceholder => ShowPlaceholder && (!HasRecentPhotos || IsCollageMode);

    public bool ShowRecentStrip => HasRecentPhotos && !ShowPlaceholder;

    public bool ShowFullWidthStartButtons => ShowStartButtons && !HasRecentPhotos;
    public bool ShowCompactActionBar      => ShowStartButtons && HasRecentPhotos;

    public bool ShowPickPhotoToolbarButton => HasResult && !IsCollageMode;

    public bool ShowStartButtons => !HasResult && !IsCollageMode;

    public string EmptyStateText => IsCollageMode ? Loc.T("Add photos to the collage") : Loc.T("No photo selected");
    public string EmptyStageText => IsCollageMode || IsCollageExportMode ? Loc.T("Add photos to start a collage") : Loc.T("Open a photo to start");

    public bool IsCollageExportMode => Settings.ExportMode is ExportMode.Collage or ExportMode.CollageInfoOnly;
    public string MainPhotoButtonLabel => IsCollageExportMode ? Loc.T("Add Photos") : Loc.T("Pick a Photo");

    [RelayCommand]
    private async Task PickMainPhoto()
    {
        if (IsCollageExportMode) await AddPhotosToCollageAsync();
        else await PickPhotoAsync();
    }

    [RelayCommand]
    private async Task PickForEmptyState() => await PickMainPhoto();

    public MaterialIconKind SaveIconKind  => IsSaved ? MaterialIconKind.Check : MaterialIconKind.ContentSaveOutline;
    public string           SaveButtonText => IsSaved ? Loc.T("Saved!") : Settings.SaveButtonLabel;

    private DispatcherTimer? _saveConfirmTimer;

    partial void OnIsGeneratingChanged(bool value)
    {
        RaiseUpdatingStateChanged();
        OnPropertyChanged(nameof(ShowPlaceholder));
        OnPropertyChanged(nameof(ShowEmptyBrowserGrid));
        OnPropertyChanged(nameof(ShowEmptyDashedPlaceholder));
        OnPropertyChanged(nameof(ShowRecentStrip));
        RegenerateCommand.NotifyCanExecuteChanged();
    }
    partial void OnIsRegenerateAvailableChanged(bool value)
    {
        RegenerateCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ShowRegenerate)); OnPropertyChanged(nameof(ShowPill));
    }
    partial void OnOriginalBitmapChanged(Bitmap? oldValue, Bitmap? newValue) => Bitmaps.Retire(oldValue);
    partial void OnPaletteBitmapChanged(Bitmap? oldValue, Bitmap? newValue) => Bitmaps.Retire(oldValue);
    partial void OnCollagePreviewBitmapChanged(Bitmap? oldValue, Bitmap? newValue) => Bitmaps.Retire(oldValue);
    partial void OnPaletteBitmapChanged(Bitmap? value)
    {
        RaiseUpdatingStateChanged();
        OnPropertyChanged(nameof(ShowPlaceholder));
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(ShowPickPhotoToolbarButton));
        OnPropertyChanged(nameof(ShowStartButtons));
        OnPropertyChanged(nameof(ShowEmptyBrowserGrid));
        OnPropertyChanged(nameof(ShowEmptyDashedPlaceholder));
        OnPropertyChanged(nameof(ShowRecentStrip));
        OnPropertyChanged(nameof(ShowFullWidthStartButtons));
        OnPropertyChanged(nameof(ShowCompactActionBar));
        OnPropertyChanged(nameof(DisplayedCollageBitmap));
        OnPropertyChanged(nameof(DisplayedResultBitmap));
        OnPropertyChanged(nameof(RegenerateButtonLabel));
    }
    partial void OnCollagePreviewBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(ShowPlaceholder));
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(ShowStartButtons));
        OnPropertyChanged(nameof(ShowEmptyBrowserGrid));
        OnPropertyChanged(nameof(ShowEmptyDashedPlaceholder));
        OnPropertyChanged(nameof(ShowRecentStrip));
        OnPropertyChanged(nameof(ShowFullWidthStartButtons));
        OnPropertyChanged(nameof(ShowCompactActionBar));
        OnPropertyChanged(nameof(DisplayedCollageBitmap));
        OnPropertyChanged(nameof(DisplayedResultBitmap));
    }
    partial void OnOriginalBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(CanCompare)); OnPropertyChanged(nameof(ShowPill));
        OnPropertyChanged(nameof(DisplayedResultBitmap));
        OnPropertyChanged(nameof(CanCompareToOriginal));
    }
    partial void OnErrorMessageChanged(string? value)
    {
        ErrorDetails = null;
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowPlaceholder));
        OnPropertyChanged(nameof(ShowEmptyBrowserGrid));
        OnPropertyChanged(nameof(ShowEmptyDashedPlaceholder));
        OnPropertyChanged(nameof(ShowRecentStrip));
    }
    partial void OnIsSavedChanged(bool value)
    {
        OnPropertyChanged(nameof(SaveIconKind));
        OnPropertyChanged(nameof(SaveButtonText));
    }

    partial void OnIsCollageModeChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowRegenerate)); OnPropertyChanged(nameof(ShowFilmstrip)); OnPropertyChanged(nameof(ShowPill));
        SavePngCommand.NotifyCanExecuteChanged();
        RaiseShellTextsChanged();
        OnPropertyChanged(nameof(CanCompare)); OnPropertyChanged(nameof(ShowPill));
        RegenerateCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ShowPlaceholder));
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(ShowPickPhotoToolbarButton));
        OnPropertyChanged(nameof(ShowStartButtons));
        OnPropertyChanged(nameof(ShowEmptyBrowserGrid));
        OnPropertyChanged(nameof(ShowEmptyDashedPlaceholder));
        OnPropertyChanged(nameof(ShowRecentStrip));
        OnPropertyChanged(nameof(ShowFullWidthStartButtons));
        OnPropertyChanged(nameof(ShowCompactActionBar));
        OnPropertyChanged(nameof(DisplayedResultBitmap));
        OnPropertyChanged(nameof(CanCompareToOriginal));
        OnPropertyChanged(nameof(EmptyStateText));
        OnPropertyChanged(nameof(RegenerateButtonLabel));
    }

    [RelayCommand]
    private async Task PickPhotoAsync()
    {
        if (IsCollageMode || PickImageAsync == null) return;
        var picked = await PickImageAsync();
        if (picked == null) return;

        await IngestNewPhotoAsync(picked.Value.Stream, picked.Value.FileName);
    }

    private bool _isStacking;

    [RelayCommand]
    private async Task StackPhotosAsync()
    {
        if (_isStacking || IsCollageMode || PickStackFramesAsync == null) return;
        var picked = await PickStackFramesAsync();
        if (picked == null || picked.Count == 0) return;

        _isStacking = true;
        IsGenerating = true;
        ErrorMessage = null;
        try
        {
            var frames = picked.OrderBy(p => p.FileName, StringComparer.OrdinalIgnoreCase).ToList();
            var paths = new List<string>();
            foreach (var (stream, fileName) in frames)
            {
                var tempPath = PhotoTempFiles.New(fileName);
                await using (var fs = File.Create(tempPath))
                    await stream.CopyToAsync(fs);
                await stream.DisposeAsync();
                paths.Add(tempPath);
            }

            if (paths.Count < 2)
            {
                ErrorMessage = Loc.T("Pick at least two frames to stack");
                return;
            }

            var resultName = Path.GetFileNameWithoutExtension(frames[0].FileName) + "_stack.jpg";
            var resultPath = PhotoTempFiles.New(resultName);
            var options = new FocusStackOptions(Settings.IsMobile ? Settings.WorkingMaxDimension : 32768);
            await FocusStackService.RenderAsync(paths, resultPath, options, null, CancellationToken.None);

            IsGenerating = false;
            await IngestFromStablePathAsync(resultPath, resultName, addToRecent: true);
        }
        catch (Exception ex)
        {
            ShowError("Focus stacking failed", ex);
        }
        finally
        {
            _isStacking = false;
            IsGenerating = false;
        }
    }

    private static async Task<FileEntry> BuildCollageEntryAsync(string tempPath, string fileName)
    {
        var entry = new FileEntry(fileName, tempPath);
        try
        {
            var bmp = await Task.Run(() =>
            {
                using var ms = ImageLoader.LoadThumbnail(tempPath, 120, 120);
                return new Bitmap(ms);
            });
            entry.ThumbnailBitmap = bmp;
        }
        catch { }
        return entry;
    }

    [RelayCommand]
    private async Task AddPhotosToCollageAsync()
    {
        if (PickImagesAsync == null) return;
        var picked = await PickImagesAsync();
        if (picked == null || picked.Count == 0) return;

        IsCollageMode = true;
        Settings.ShowCollageOptions = true;

        _suspendTrayNotifications = true;
        try
        {
            foreach (var (stream, fileName) in picked)
            {
                var tempPath = PhotoTempFiles.New(fileName);
                await using (var fs = File.Create(tempPath))
                    await stream.CopyToAsync(fs);
                await stream.DisposeAsync();

                CollageItems.Add(await BuildCollageEntryAsync(tempPath, fileName));
            }
        }
        finally
        {
            _suspendTrayNotifications = false;
        }

        OnCollageTrayChanged();
    }

    private async Task SyncCollageModeWithExportModeAsync()
    {
        if (_isSyncingCollageMode)
        {
            _collageSyncPending = true;
            return;
        }

        _isSyncingCollageMode = true;
        try
        {
            do
            {
                _collageSyncPending = false;
                await SyncCollageModeStepAsync();
            } while (_collageSyncPending);
        }
        finally
        {
            _isSyncingCollageMode = false;
        }
    }

    private async Task SyncCollageModeStepAsync()
    {
        bool wantsCollage = IsCollageExportMode;

        bool keptTray = !IsCollageMode && CollageItems.Count > 1;

        if (wantsCollage && !IsCollageMode && (keptTray || _currentSourcePath != null && File.Exists(_currentSourcePath)))
        {
            var migrated = keptTray ? null
                : await BuildCollageEntryAsync(_currentSourcePath!, _lastFileName ?? Path.GetFileName(_currentSourcePath!));

            OriginalBitmap = null;
            PaletteBitmap  = null;
            _cards.Forget();
            OutputSizeText = null;
            _collageExifSourcePath = null;
            _currentSourcePath = null;
            Settings.HasPhoto = false;
            _lastFileName  = null;
            SavePngCommand.NotifyCanExecuteChanged();

            if (migrated != null)
            {
                CollageItems.Clear();
                CollageItems.Add(migrated);
            }
            IsCollageMode = true;
            Settings.ShowCollageOptions = true;
            OnCollageTrayChanged();
        }
        else if (!wantsCollage && IsCollageMode)
        {
            var first = CollageItems.Count > 0 ? CollageItems[0] : null;

            IsCollageMode = false;
            Settings.ShowCollageOptions = false;
            _collageExifSourcePath = null;
            CollagePreviewBitmap = null;
            ErrorMessage   = null;
            FileInfoText   = null;
            OutputSizeText = null;
            _cards.Forget();
            IsRegenerateAvailable = false;
            SavePngCommand.NotifyCanExecuteChanged();

            if (first != null)
                await IngestFromStablePathAsync(first.FullPath, first.FileName, addToRecent: true);
            else
            {
                Settings.SelectedPhotoCount = 0;
                Settings.ExportMode = ExportModeRules.ClosestValidMode(Settings.ExportMode, 0);
            }
        }
    }

    [RelayCommand]
    private void RemoveFromCollage(FileEntry entry)
    {
        CollageItems.Remove(entry);
        if (RecentPhotos.All(r => r.FullPath != entry.FullPath)) DeleteCopy(entry.FullPath);
    }

    private static void DeleteCopy(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [RelayCommand]
    private void MoveCollageItemUp(FileEntry entry)
    {
        int i = CollageItems.IndexOf(entry);
        if (i > 0) CollageItems.Move(i, i - 1);
    }

    [RelayCommand]
    private void MoveCollageItemDown(FileEntry entry)
    {
        int i = CollageItems.IndexOf(entry);
        if (i >= 0 && i < CollageItems.Count - 1) CollageItems.Move(i, i + 1);
    }

    private async Task RenderCollagePreviewAsync()
    {
        var token = _cards.Begin();

        IsGenerating = false;

        if (CollageItems.Count == 0) return;

        try
        {
            var sources = CollageItems.Select(i => i.FullPath).ToList();
            CollagePreviewBitmap = await _cards.PreviewCollageAsync(sources, Settings, token);
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private async Task GenerateCollagePaletteAsync()
    {
        var token = _cards.Begin();

        OriginalBitmap = null;
        ErrorMessage   = null;
        _cards.Forget();
        _saveConfirmTimer?.Stop();
        IsSaved = false;
        SavePngCommand.NotifyCanExecuteChanged();

        if (CollageItems.Count == 0) return;

        IsGenerating = true;
        try
        {
            var sources = CollageItems.Select(i => i.FullPath).ToList();
            FileInfoText = Loc.N(sources.Count, "Collage · {0} photo", "Collage · {0} photos");
            var card = await _cards.RenderCollageAsync(sources, Settings, token);
            OutputSizeText = card.SizeText;
            PaletteBitmap  = new Bitmap(card.Path);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ShowError("Collage generation failed", ex);
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                IsGenerating = false;
                SavePngCommand.NotifyCanExecuteChanged();
            }
        }
    }

    private void ShowError(string what, Exception ex)
    {
        AppLogger.LogError(what, ex);
        ErrorMessage = ErrorDescription.Of(ex);
        ErrorDetails = ex.ToString();
    }

    [RelayCommand(CanExecute = nameof(CanSavePng))]
    private async Task SavePng()
    {
        if (!IsCollageMode)
        {
            await SaveCardAsync();
            return;
        }
        if (CollageItems.Count > 0 && (_cards.CurrentPath == null || IsRegenerateAvailable))
        {
            await GenerateCollagePaletteAsync();
            IsRegenerateAvailable = false;
        }
        if (SavePngAsync == null || _cards.CurrentPath is not { } rendered) return;
        if (await SavePngAsync(SuggestedFileName.BuildCollage(_cards.Extension), rendered)) ShowSaved();
    }

    private async Task SaveCardAsync()
    {
        if (_currentSourcePath is not { } source) return;
        var photo = new FileEntry(_lastFileName ?? Path.GetFileName(source), source);
        var entry = RecentPhotos.FirstOrDefault(r => r.IsCurrent);
        var size = OutputSizeText;
        bool saved = await Settings.Process.ExportCardsAsync([photo], async (_, token) =>
        {
            var name = SuggestedFileName.Build(photo.FileName, Settings.ExportMode, Settings.FileExtension);
            var card = await _cards.RenderFullAsync(source, Settings, token);
            size = card.SizeText;
            await SaveToGalleryAsync(name, card.Path);
        });
        if (!saved) return;
        OutputSizeText = size;
        if (entry != null) entry.IsExported = true;
        ShowSaved();
    }

    private async Task SaveAllCardsAsync()
    {
        var export = PaletteExportSettings.SnapshotFrom(Settings) with { HalfSize = false };
        var look = Settings.CardLook;
        var adjust = Settings.CardBatchAdjust;
        var masks = Settings.CardMasks;
        var taken = new HashSet<string>();
        var folder = Path.Combine(Path.GetTempPath(), "phspectre-export");
        await Settings.Process.ExportCardsAsync(RecentPhotos.ToList(), async (photo, token) =>
        {
            Directory.CreateDirectory(folder);
            var file = SafeFiles.Unused(folder, SuggestedFileName.Build(photo.FileName, export.Mode, export.FileExtension),
                taken, avoidExisting: false);
            await PaletteExportService.ExportFileAsync(photo.FullPath, file, export, adjust, look, masks, token);
            await SaveToGalleryAsync(Path.GetFileName(file), file);
            photo.IsExported = true;
        });
    }

    private async Task SaveToGalleryAsync(string name, string file)
    {
        try
        {
            if (SavePngAsync == null || !await SavePngAsync(name, file))
                throw new IOException(Loc.T("gallery refused the file"));
        }
        finally { DeleteCopy(file); }
    }

    private void ShowSaved()
    {
        _saveConfirmTimer?.Stop();
        IsSaved = true;
        _saveConfirmTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _saveConfirmTimer.Tick += (_, _) =>
        {
            _saveConfirmTimer!.Stop();
            IsSaved = false;
        };
        _saveConfirmTimer.Start();
    }

    private bool CanSavePng() =>
        (IsCollageMode ? CollageItems.Count > 0 : PaletteBitmap != null) && !IsGenerating;

    private async Task IngestNewPhotoAsync(Stream sourceStream, string fileName)
    {
        var newSourcePath = PhotoTempFiles.New(fileName);
        await using (var fs = File.Create(newSourcePath))
            await sourceStream.CopyToAsync(fs);
        await sourceStream.DisposeAsync();

        await IngestFromStablePathAsync(newSourcePath, fileName, addToRecent: true);
    }

    [RelayCommand]
    private async Task SelectRecentPhotoAsync(FileEntry entry)
    {
        if (IsCollageMode) return;
        if (!File.Exists(entry.FullPath))
        {
            RecentPhotos.Remove(entry);
            return;
        }
        var idx = RecentPhotos.IndexOf(entry);
        if (idx > 0) RecentPhotos.Move(idx, 0);
        await IngestFromStablePathAsync(entry.FullPath, entry.FileName, addToRecent: false);
    }

    private static bool SameLength(string path, long len)
    {
        try { return len > 0 && new FileInfo(path).Length == len; } catch { return false; }
    }

    private async Task IngestFromStablePathAsync(string path, string fileName, bool addToRecent)
    {
        _cards.Cancel();

        _currentSourcePath = path;
        Settings.HasPhoto = true;
        _lastFileName = fileName;
        foreach (var r in RecentPhotos) r.IsCurrent = false;
        if (!addToRecent) RecentPhotos.FirstOrDefault(r => r.FullPath == path)?.IsCurrent = true;

        if (addToRecent)
        {
            long len = 0;
            try { len = new FileInfo(path).Length; } catch { }
            foreach (var dup in RecentPhotos
                         .Where(r => (r.FullPath == path || (r.FileName == fileName && SameLength(r.FullPath, len)))).ToList())
                RecentPhotos.Remove(dup);

            var entry = new FileEntry(fileName, path);
            entry.IsCurrent = true;
            RecentPhotos.Insert(0, entry);
            _ = LoadRecentThumbnailAsync(entry);

            while (RecentPhotos.Count > MaxRecentPhotos)
            {
                var evicted = RecentPhotos[^1];
                RecentPhotos.RemoveAt(RecentPhotos.Count - 1);
                if (evicted.FullPath != _currentSourcePath && CollageItems.All(c => c.FullPath != evicted.FullPath))
                    DeleteCopy(evicted.FullPath);
            }
        }

        var metaPath = _currentSourcePath;
        var (metaRead, recipeRead) = await Task.Run(() => (PaletteImageRenderer.ReadMetadata(metaPath), RecipeReader.Read(metaPath)));
        if (_currentSourcePath != metaPath) return;
        Settings.LoadMetadataFields(metaRead, recipeRead);
        Settings.NotifyPhotoChanged();
        IsRegenerateAvailable = false;
        Settings.SelectedPhotoCount = 1;
        Settings.ExportMode = ExportModeRules.ClosestValidMode(Settings.ExportMode, 1);

        if (Settings.ShowCardBody) await RenderCurrentAsync();
        else PaletteBitmap = null;
    }

    private static async Task LoadRecentThumbnailAsync(FileEntry entry)
    {
        try
        {
            var bmp = await Task.Run(() =>
            {
                using var ms = ImageLoader.LoadThumbnail(entry.FullPath, 120, 120);
                return new Bitmap(ms);
            });
            entry.ThumbnailBitmap = bmp;
        }
        catch { }
    }

    private async Task RenderCurrentAsync(bool keepPrevious = false)
    {
        if (_currentSourcePath == null) return;
        var sourcePath = _currentSourcePath;

        if (!keepPrevious) _liveDebounceCts?.Cancel();
        var token = _cards.Begin();

        ErrorMessage   = null;
        if (!keepPrevious)
        {
            OriginalBitmap = null;
            PaletteBitmap  = null;
            FileInfoText   = null;
            OutputSizeText = null;
            _cards.Forget();
            IsComparingToOriginal = false;
        }
        _saveConfirmTimer?.Stop();
        IsSaved = false;
        SavePngCommand.NotifyCanExecuteChanged();

        IsGenerating = true;
        try
        {
            var working = await Task.Run(() => ImageLoader.LoadWorkingCopy(sourcePath, MaxWorkingDimension), token);
            if (token.IsCancellationRequested) { working.Dispose(); return; }

            OriginalBitmap = Bitmaps.From(working);
            FileInfoText = $"{_lastFileName}  ·  {working.Width}×{working.Height}";

            var card = await _cards.RenderSingleAsync(working, sourcePath, Settings, halfSize: false, token);
            OutputSizeText = card.SizeText;
            PaletteBitmap  = new Bitmap(card.Path);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ShowError("Card rendering failed", ex);
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                IsGenerating = false;
                SavePngCommand.NotifyCanExecuteChanged();
            }
        }
    }
}
