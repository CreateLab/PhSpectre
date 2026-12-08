using PhSpectre.Localization;
using System;
using System.Diagnostics;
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
using PhSpectre.Models;
using PhSpectre.Recipes;
using PhSpectre.Rendering;
using PhSpectre.Services;
using PhSpectre.Services.Raw;
using PhSpectre.Avalonia.Models;
using PhSpectre.Avalonia.Services;
using SixLabors.ImageSharp;

namespace PhSpectre.Avalonia.ViewModels;

public enum BatchExportState { Idle, Running, Cancelling, Finished, Cancelled }

public partial class MainWindowViewModel : ViewModelBase
{
    public SettingsViewModel Settings { get; } = new();

    [ObservableProperty] private ObservableCollection<FileEntry> _files = [];
    [ObservableProperty] private FileEntry? _selectedFile;
    [ObservableProperty] private Bitmap?    _originalBitmap;
    [ObservableProperty] private Bitmap?    _paletteBitmap;
    [ObservableProperty] private bool       _isGenerating;
    [ObservableProperty] private bool       _isComparingToOriginal;

    public Bitmap? DisplayedSingleBitmap => IsComparingToOriginal ? OriginalBitmap : PaletteBitmap;

    partial void OnIsComparingToOriginalChanged(bool value) { OnPropertyChanged(nameof(DisplayedSingleBitmap)); OnPropertyChanged(nameof(CompareIndex)); }
    partial void OnOriginalBitmapChanged(Bitmap? value)      { OnPropertyChanged(nameof(DisplayedSingleBitmap)); OnPropertyChanged(nameof(CanCompare)); OnPropertyChanged(nameof(ShowPill)); }

    [RelayCommand]
    private void ToggleCompareToOriginal() => IsComparingToOriginal = !IsComparingToOriginal;

    public int CompareIndex
    {
        get => IsComparingToOriginal ? 1 : 0;
        set => IsComparingToOriginal = value == 1;
    }
    private bool _stripOpen = true;
    public bool StripOpen { get => _stripOpen; set { if (SetProperty(ref _stripOpen, value)) OnPropertyChanged(nameof(StripToggleIcon)); } }
    public Material.Icons.MaterialIconKind StripToggleIcon => _stripOpen ? Material.Icons.MaterialIconKind.ChevronDown : Material.Icons.MaterialIconKind.ChevronUp;

    [RelayCommand] private void ToggleStrip() => StripOpen = !StripOpen;

    public bool CanCompare => !IsCollageMode && OriginalBitmap != null;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    [RelayCommand]
    private void DismissError() => ErrorMessage = null;

    [RelayCommand]
    private void RetryRender()
    {
        if (IsCollageMode) _ = GenerateCollagePaletteAsync();
        else if (SelectedFile != null) _ = GeneratePaletteAsync(SelectedFile, keepPrevious: true);
    }

    public string PhotosHeaderText
    {
        get
        {
            var exported = Files.Count(f => f.IsExported);
            int shown = Files.Count(f => f.IsShown);
            var count = shown == Files.Count ? Loc.N(Files.Count, "{0} PHOTO", "{0} PHOTOS") : Loc.F("{0} of {1} PHOTOS", shown, Files.Count);
            return exported > 0 ? $"{count} · {Loc.F("{0} EXPORTED", exported)}" : count;
        }
    }
    public bool HasPhotos => Files.Count > 0;
    public string EmptyStageText => !HasPhotos ? Loc.T("Open a folder of photos to begin")
        : IsCollageMode ? Loc.T("Tick two or more photos in the strip below") : Loc.T("Pick a photo from the strip below");

    public string SuggestedNameText => IsCollageMode
        ? SuggestedFileName.BuildCollage(Settings.FileExtension)
        : SuggestedFileName.Build(SelectedFile?.FileName, Settings.ExportMode, Settings.FileExtension);

    private void RaiseSuggestedNameChanged() => OnPropertyChanged(nameof(SuggestedNameText));
    [ObservableProperty] private string?    _errorMessage;
    [ObservableProperty] private string?    _errorDetails;
    [ObservableProperty] private bool       _isListView = false;
    [ObservableProperty] private string?    _fileInfoText;
    [ObservableProperty] private string?    _outputSizeText;
    [ObservableProperty] private bool       _isRegenerateAvailable;

    [ObservableProperty] private bool _isCollageMode;
    [ObservableProperty] private ObservableCollection<FileEntry> _collageItems = [];

    [ObservableProperty] private Bitmap? _collagePreviewBitmap;
    public Bitmap? DisplayedCollageBitmap => PaletteBitmap ?? CollagePreviewBitmap;

    public string RegenerateButtonLabel => IsCollageMode && PaletteBitmap == null ? Loc.T("Generate") : Loc.T("Regenerate");

    [ObservableProperty] private BatchExportState _batchState = BatchExportState.Idle;
    [ObservableProperty] private int       _batchTotal;
    [ObservableProperty] private int       _batchProcessed;
    [ObservableProperty] private string?   _batchCurrentFileName;
    [ObservableProperty] private string?   _batchResultText;
    [ObservableProperty] private ObservableCollection<BatchExportError> _batchErrors = [];

    public bool    IsUpdateAvailable  => AppUpdateService.Instance.IsAvailable;
    public string  UpdateBannerText   => Loc.F("Update available: {0}", AppUpdateService.Instance.LatestVersionText);
    public Func<string, Task>? OpenUrlAsync { get; set; }

    [RelayCommand]
    private async Task OpenUpdateUrl()
    {
        if (OpenUrlAsync != null && AppUpdateService.Instance.ReleaseUrl is { } url)
            await OpenUrlAsync(url);
    }

    [RelayCommand]
    private void DismissUpdate() => AppUpdateService.Instance.Dismiss();

    public bool IsGridView
    {
        get => !IsListView;
        set => IsListView = !value;
    }

    public bool ShowResultPlaceholder =>
        !IsGenerating && string.IsNullOrEmpty(ErrorMessage) &&
        (IsCollageMode ? DisplayedCollageBitmap == null : PaletteBitmap == null);

    public string OriginalPanePlaceholderText => Loc.T("No photo selected");

    public bool ShowUpdatingPill        => IsGenerating && PaletteBitmap != null && !IsCollageMode;
    public bool ShowRegenerate => IsCollageMode && IsRegenerateAvailable;
    public bool ShowPill => ShowUpdatingPill || CanCompare || ShowRegenerate;
    public bool ShowGeneratingTextSingle => IsGenerating && !ShowUpdatingPill;
    public double SinglePreviewOpacity  => ShowUpdatingPill ? 0.4 : 1.0;

    private void RaiseUpdatingStateChanged()
    {
        OnPropertyChanged(nameof(ShowUpdatingPill)); OnPropertyChanged(nameof(ShowPill));
        OnPropertyChanged(nameof(ShowGeneratingTextSingle));
        OnPropertyChanged(nameof(SinglePreviewOpacity));
    }

    partial void OnIsGeneratingChanged(bool value)    { OnPropertyChanged(nameof(ShowResultPlaceholder)); RaiseUpdatingStateChanged(); RegenerateCommand.NotifyCanExecuteChanged(); }
    partial void OnOriginalBitmapChanged(Bitmap? oldValue, Bitmap? newValue) => Bitmaps.Retire(oldValue);
    partial void OnPaletteBitmapChanged(Bitmap? oldValue, Bitmap? newValue) => Bitmaps.Retire(oldValue);
    partial void OnCollagePreviewBitmapChanged(Bitmap? oldValue, Bitmap? newValue) => Bitmaps.Retire(oldValue);
    partial void OnPaletteBitmapChanged(Bitmap? value)
    {
        RaiseUpdatingStateChanged();
        OnPropertyChanged(nameof(ShowResultPlaceholder));
        OnPropertyChanged(nameof(DisplayedCollageBitmap));
        OnPropertyChanged(nameof(RegenerateButtonLabel));
        OnPropertyChanged(nameof(DisplayedSingleBitmap));
    }
    partial void OnCollagePreviewBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(ShowResultPlaceholder));
        OnPropertyChanged(nameof(DisplayedCollageBitmap));
    }
    partial void OnErrorMessageChanged(string? value)  { ErrorDetails = null; OnPropertyChanged(nameof(ShowResultPlaceholder)); OnPropertyChanged(nameof(HasError)); }
    partial void OnIsRegenerateAvailableChanged(bool value)
    {
        RegenerateCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ShowRegenerate)); OnPropertyChanged(nameof(ShowPill));
    }

    partial void OnIsCollageModeChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowRegenerate)); OnPropertyChanged(nameof(ShowPill));
        OnPropertyChanged(nameof(EmptyStageText));
        OnPropertyChanged(nameof(CanCompare)); OnPropertyChanged(nameof(ShowPill));
        RaiseSuggestedNameChanged();
        OnPropertyChanged(nameof(ShowSaveAllButton));
        OnPropertyChanged(nameof(OriginalPanePlaceholderText));
        OnPropertyChanged(nameof(ShowResultPlaceholder));
        OnPropertyChanged(nameof(RegenerateButtonLabel));
        RegenerateCommand.NotifyCanExecuteChanged();
        SaveAllCommand.NotifyCanExecuteChanged();
        SavePngAsync2Command.NotifyCanExecuteChanged();
        EnterCollageModeCommand.NotifyCanExecuteChanged();
    }

    private bool HasActiveContent => IsCollageMode ? CollageItems.Count > 0 : SelectedFile != null;

    private bool CanRegenerate() => IsRegenerateAvailable && HasActiveContent && !IsBatchActive && !IsGenerating;

    [RelayCommand(CanExecute = nameof(CanRegenerate))]
    private async Task Regenerate()
    {
        if (IsCollageMode)
            await GenerateCollagePaletteAsync();
        else
            await GeneratePaletteAsync(SelectedFile);
        IsRegenerateAvailable = false;
    }

    public string FilePositionText
    {
        get
        {
            if (Files.Count == 0) return Loc.T("No photos");
            if (SelectedFile == null) return Loc.N(Files.Count, "{0} photo", "{0} photos");
            var idx = Files.IndexOf(SelectedFile) + 1;
            return Loc.N(Files.Count, "{1} of {0} photo", "{1} of {0} photos", idx);
        }
    }

    public bool IsBatchActive     => BatchState is BatchExportState.Running or BatchExportState.Cancelling;
    public bool ShowSaveAllButton => !IsBatchActive && !IsCollageMode;
    public bool ShowBatchProgress => IsBatchActive;
    public bool ShowBatchResult   => BatchState is BatchExportState.Finished or BatchExportState.Cancelled;
    public bool BatchHasErrors    => BatchErrors.Count > 0;
    public string IdleButtonText   => Loc.N(Files.Count, "Save all · {0} photo", "Save all · {0} photos");

    private void SyncCardExport()
    {
        Settings.CardCanSaveAll = ShowSaveAllButton && Files.Count > 1;
        Settings.CardSaveAllText = Loc.N(Files.Count, "Export all {0} photo…", "Export all {0} photos…");
    }
    public string ActiveButtonText => BatchState == BatchExportState.Cancelling ? Loc.T("Cancelling…") : Loc.T("Cancel");
    public double BatchProgressPercent => BatchTotal == 0 ? 0 : BatchProcessed * 100.0 / BatchTotal;
    public string BatchProgressText    => BatchTotal == 0 ? "" : $"{BatchProcessed} / {BatchTotal} ({(int)BatchProgressPercent}%)";

    partial void OnBatchStateChanged(BatchExportState value)
    {
        OnPropertyChanged(nameof(IsBatchActive));
        OnPropertyChanged(nameof(ShowSaveAllButton));
        OnPropertyChanged(nameof(ShowBatchProgress));
        OnPropertyChanged(nameof(ShowBatchResult));
        OnPropertyChanged(nameof(ActiveButtonText));
        SavePngAsync2Command.NotifyCanExecuteChanged();
        SaveAllCommand.NotifyCanExecuteChanged();
        CancelBatchCommand.NotifyCanExecuteChanged();
        OpenFolderCommand.NotifyCanExecuteChanged();
        RegenerateCommand.NotifyCanExecuteChanged();
    }
    partial void OnBatchProcessedChanged(int value) { OnPropertyChanged(nameof(BatchProgressPercent)); OnPropertyChanged(nameof(BatchProgressText)); OnPropertyChanged(nameof(BatchHeadline)); }
    partial void OnBatchTotalChanged(int value)     { OnPropertyChanged(nameof(BatchProgressPercent)); OnPropertyChanged(nameof(BatchProgressText)); OnPropertyChanged(nameof(BatchHeadline)); }

    public Func<Task<string?>>?                 PickFolderAsync      { get; set; }
    public Func<string, string, Task<string?>>? SavePngAsync         { get; set; }
    public Func<string, Task<string?>>?          PickBatchFolderAsync { get; set; }

    private string?                  _collageExifSourcePath;
    private CancellationTokenSource? _thumbnailCts;
    private CancellationTokenSource? _batchCts;
    private DispatcherTimer?         _batchCancelGuardTimer;
    private DispatcherTimer?         _batchResultTimer;
    private DispatcherTimer?         _toastTimer;
    private string?                  _toastPath;
    private bool                     _batchCancelGuardActive;
    private string?                  _lastBatchDestFolder;

    public MainWindowViewModel()
    {
        _files.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(PhotosHeaderText));
            OnPropertyChanged(nameof(HasPhotos));
            OnPropertyChanged(nameof(CanRank));
            OnPropertyChanged(nameof(QualityButtonText));
            OnPropertyChanged(nameof(EmptyStageText));
            OnPropertyChanged(nameof(FilePositionText));
            OnPropertyChanged(nameof(IdleButtonText));
            SaveAllCommand.NotifyCanExecuteChanged();
        };

        _batchErrors.CollectionChanged += (_, _) => OnPropertyChanged(nameof(BatchHasErrors));

        _collageItems.CollectionChanged += (_, _) =>
        {
            for (int i = 0; i < CollageItems.Count; i++)
                CollageItems[i].IsCollageExifSource = i == 0;

            RegenerateCommand.NotifyCanExecuteChanged();
            if (IsCollageMode) OnCollageTrayChanged();
        };

        Settings.PropertyChanged += OnSettingsPropertyChanged;
        Settings.TopModeHandler = HandleTopMode;
        Settings.Main = this;
        Settings.PhotosProvider = ShownFiles;
        Settings.CurrentPhotoProvider = () => SelectedFile;
        Settings.SelectPhotoAction = f => SelectedFile = f;
        Settings.OpenPhotosCommand = OpenFolderCommand;
        Settings.CardSaveCommand = SavePngAsync2Command;
        Settings.CardSaveAllCommand = SaveAllCommand;
        PropertyChanged += (_, e) => { if (e.PropertyName is nameof(ShowSaveAllButton) or nameof(IdleButtonText)) SyncCardExport(); };
        SyncCardExport();

        Settings.Stack.ResultPathFor = frames => Path.Combine(Path.GetDirectoryName(frames[0])!,
            Path.GetFileNameWithoutExtension(frames[0]) + "_stack.jpg");
        Settings.Stack.OpenResultAsync = path =>
        {
            LoadFolder(Path.GetDirectoryName(path)!);
            SelectedFile = Files.FirstOrDefault(f => string.Equals(f.FullPath, path, StringComparison.OrdinalIgnoreCase));
            return Task.CompletedTask;
        };
        Settings.McpAutomation = new AppAutomation(this);
        SettingsStorage.Apply(Settings, SettingsStorage.Load());
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != null && SettingsStorage.IsPersistedProperty(e.PropertyName))
                SettingsStorage.Save(SettingsStorage.Capture(Settings));
        };
        Settings.Stack.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != null && SettingsStorage.IsPersistedStackProperty(e.PropertyName))
                SettingsStorage.Save(SettingsStorage.Capture(Settings));
        };

        AppUpdateService.Instance.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppUpdateService.IsAvailable) or nameof(AppUpdateService.LatestVersionText))
            {
                OnPropertyChanged(nameof(IsUpdateAvailable));
                OnPropertyChanged(nameof(UpdateBannerText));
            }
        };
    }

    private void OnCollageTrayChanged()
    {
        Settings.SelectedPhotoCount = CollageItems.Count;
        Settings.ExportMode = ExportModeRules.ClosestValidMode(Settings.ExportMode, CollageItems.Count);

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
        SavePngAsync2Command.NotifyCanExecuteChanged();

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

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SettingsViewModel.ExportMode) or nameof(SettingsViewModel.OutputFormat))
            RaiseSuggestedNameChanged();

        if (SettingsViewModel.IsUiOnlyProperty(e.PropertyName)) return;
        if (!HasActiveContent || IsBatchActive || Settings.IsBulkLoading) return;

        if (IsCollageMode)
        {
            ErrorMessage = null;
            IsRegenerateAvailable = true;
            return;
        }

        if (!Settings.ShowCardBody) return;
        ScheduleLiveRender();
    }

    private const int LiveRenderDebounceMs = 300;

    private readonly CardRenderController _cards = new();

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

        if (cts.IsCancellationRequested || IsCollageMode || SelectedFile == null || IsBatchActive) return;
        if (IsPreviewCurrent(SelectedFile.FullPath)) return;
        await GeneratePaletteAsync(SelectedFile, keepPrevious: true);
    }

    partial void OnIsListViewChanged(bool value) => OnPropertyChanged(nameof(IsGridView));

    partial void OnSelectedFileChanged(FileEntry? value)
    {
        SelectionMarksChanged();
        RaiseSuggestedNameChanged();
        Settings.HasPhoto = value != null;
        _liveDebounceCts?.Cancel();
        OnPropertyChanged(nameof(FilePositionText));
        SavePngAsync2Command.NotifyCanExecuteChanged();
        Settings.NotifyPhotoChanged();
        _ = LoadMetadataAsync(value);
        IsRegenerateAvailable = false;
        if (!IsCollageMode)
        {
            Settings.SelectedPhotoCount = value != null ? 1 : 0;
            Settings.ExportMode = ExportModeRules.ClosestValidMode(Settings.ExportMode, value != null ? 1 : 0);
            if (Settings.ShowCardBody) _ = GeneratePaletteAsync(value);
            else { PaletteBitmap = null; }
        }
    }

    private async Task LoadMetadataAsync(FileEntry? file)
    {
        PaletteImageRenderer.PhotoMetadata? meta = null; FilmRecipe? recipe = null;
        if (file != null)
            (meta, recipe) = await Task.Run(() => (PaletteImageRenderer.ReadMetadata(file.FullPath), RecipeReader.Read(file.FullPath)));
        if (SelectedFile != file) return;
        Settings.LoadMetadataFields(meta, recipe);
        Settings.NotifyPhotoChanged();
    }

    private void HandleTopMode(int index)
    {
        if (index == 2)
        {
            if (!IsCollageMode)
            {
                EnterCollageMode();
                if (CollageItems.Count > 1) OnCollageTrayChanged();
                else
                {
                    ClearCollage();
                    if (SelectedFile != null) SelectedFile.IsChecked = true;
                }
            }
            return;
        }

        if (IsCollageMode) ExitCollageMode();
        Settings.ApplyTopMode(index);
    }

    [RelayCommand(CanExecute = nameof(CanOpenFolder))]
    private async Task OpenFolderAsync()
    {
        if (PickFolderAsync == null) return;
        var folder = await PickFolderAsync();
        if (folder == null) return;
        LoadFolder(folder);
    }

    public void LoadFolder(string folder)
    {
        if (IsCollageMode) ExitCollageMode();
        ClearCollage();

        _thumbnailCts?.Cancel();
        ResetQuality();
        // Files.Clear() alone would keep the old selection and render.
        SelectedFile = null;
        Files.Clear();

        foreach (var path in Directory.EnumerateFiles(folder)
            .Where(p => p.EndsWith(".jpg",  StringComparison.OrdinalIgnoreCase) ||
                        p.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                        p.EndsWith(".heif", StringComparison.OrdinalIgnoreCase) ||
                        p.EndsWith(".heic", StringComparison.OrdinalIgnoreCase) ||
                        p.EndsWith(".hif",  StringComparison.OrdinalIgnoreCase) ||
                        p.EndsWith(".tif",  StringComparison.OrdinalIgnoreCase) ||
                        p.EndsWith(".tiff", StringComparison.OrdinalIgnoreCase) ||
                        RawImageFormat.IsRawPath(p))
            .Where(p => !SuggestedFileName.IsGeneratedCard(p))
            .OrderBy(p => p))
        {
            var entry = new FileEntry(Path.GetFileName(path), path);
            LoadMarks(entry);
            entry.PropertyChanged += OnFileEntryPropertyChanged;
            Files.Add(entry);
        }
        ApplyFilter();

        _thumbnailCts = new CancellationTokenSource();
        _ = LoadThumbnailsAsync(_thumbnailCts.Token);

        if (Files.Count > 0) SelectedFile = Files[0];
    }

    private void OnFileEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FileEntry.IsExported)) { OnPropertyChanged(nameof(PhotosHeaderText)); return; }
        if (e.PropertyName is nameof(FileEntry.Rating) or nameof(FileEntry.Flag) && sender is FileEntry marked) { MarksChanged(marked); return; }
        if (e.PropertyName != nameof(FileEntry.IsChecked) || sender is not FileEntry entry) return;

        if (entry.IsChecked)
        {
            if (!CollageItems.Contains(entry)) CollageItems.Add(entry);
        }
        else
        {
            CollageItems.Remove(entry);
        }
    }

    private bool CanEnterCollageMode() => !IsBatchActive && !IsCollageMode;

    [RelayCommand(CanExecute = nameof(CanEnterCollageMode))]
    private void EnterCollageMode()
    {
        IsCollageMode = true;
        Settings.ShowCollageOptions = true;
        OriginalBitmap = null;
        PaletteBitmap  = null;
        CollagePreviewBitmap = null;
        FileInfoText   = null;
        OutputSizeText = null;
        _cards.Forget();
        _collageExifSourcePath = null;
        IsRegenerateAvailable = false;
        SavePngAsync2Command.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ExitCollageMode()
    {
        IsCollageMode = false;
        Settings.ShowCollageOptions = false;
        IsRegenerateAvailable = false;
        _ = GeneratePaletteAsync(SelectedFile);
    }

    private void ClearCollage()
    {
        foreach (var item in CollageItems.ToList()) item.IsChecked = false;
        CollageItems.Clear();
    }

    [RelayCommand]
    private void RemoveFromCollage(FileEntry entry) => entry.IsChecked = false;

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
        RegenerateCommand.NotifyCanExecuteChanged();
        SavePngAsync2Command.NotifyCanExecuteChanged();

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
                SavePngAsync2Command.NotifyCanExecuteChanged();
            }
        }
    }

    private void ShowError(string what, Exception ex)
    {
        AppLogger.LogError(what, ex);
        ErrorMessage = ErrorDescription.Of(ex);
        ErrorDetails = ex.ToString();
    }

    private bool CanOpenFolder() => !IsBatchActive;

    private async Task LoadThumbnailsAsync(CancellationToken token)
    {
        foreach (var entry in Files.ToList())
        {
            if (token.IsCancellationRequested) break;
            try
            {
                var path = entry.FullPath;
                var bmp = await Task.Run(() =>
                {
                    using var ms = ImageLoader.LoadThumbnail(path, 120, 120);
                    return new Bitmap(ms);
                }, token);
                entry.ThumbnailBitmap = bmp;
            }
            catch { }
        }
    }

    public void SelectPreviousFile()
    {
        var shown = ShownFiles();
        if (shown.Count == 0) return;
        var idx = SelectedFile == null ? 0 : shown.IndexOf(SelectedFile);
        if (idx > 0) SelectedFile = shown[idx - 1];
    }

    public void SelectFirstFile() { if (ShownFiles() is { Count: > 0 } shown) SelectedFile = shown[0]; }
    public void SelectLastFile()  { if (ShownFiles() is { Count: > 0 } shown) SelectedFile = shown[^1]; }

    public void SelectNextFile()
    {
        var shown = ShownFiles();
        if (shown.Count == 0) return;
        var idx = SelectedFile == null ? -1 : shown.IndexOf(SelectedFile);
        if (idx < shown.Count - 1) SelectedFile = shown[idx + 1];
    }

    [RelayCommand(CanExecute = nameof(CanSavePng))]
    private async Task SavePngAsync2()
    {
        if (IsCollageMode && CollageItems.Count > 0 && (_cards.CurrentPath == null || IsRegenerateAvailable))
        {
            await GenerateCollagePaletteAsync();
            IsRegenerateAvailable = false;
        }
        if (!IsCollageMode && SelectedFile is { } shown && (_cards.CurrentPath == null || !IsPreviewCurrent(shown.FullPath)))
        {
            await GeneratePaletteAsync(shown, keepPrevious: true);
            if (!IsPreviewCurrent(shown.FullPath))
            {
                ReportSaveProblem(Loc.F("Couldn't save: {0}", ErrorMessage ?? ""));
                return;
            }
        }
        if (SavePngAsync == null || _cards.CurrentPath is not { } rendered) return;

        string suggested, folder;
        if (IsCollageMode)
        {
            if (CollageItems.Count == 0) return;
            suggested = SuggestedFileName.BuildCollage(_cards.Extension);
            folder = ResolveSaveFolder();
        }
        else
        {
            if (SelectedFile == null) return;
            suggested = SuggestedFileName.Build(SelectedFile.FileName, Settings.ExportMode, _cards.Extension);
            folder = ResolveSaveFolder();
        }

        var dest = await SavePngAsync(suggested, folder);
        if (dest != null)
        {
            var sources = IsCollageMode ? CollageItems.Select(i => i.FullPath) : [SelectedFile!.FullPath];
            if (sources.Any(s => string.Equals(Path.GetFullPath(s), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase)))
            {
                ReportSaveProblem(Loc.T("Pick a different file name: the original is never overwritten."));
                return;
            }
            try { File.Copy(rendered, dest, overwrite: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                ReportSaveProblem(Loc.F("Couldn't save: {0}", e.Message));
                AppLogger.LogError("Saving the card failed", e);
                return;
            }
            Settings.Process.ExportStatus = Loc.F("Saved {0}", Path.GetFileName(dest));
            ShowSavedToast(dest);
            if (!IsCollageMode && SelectedFile != null) SelectedFile.IsExported = true;
            if (Settings.ShowInFolderAfterSave) RevealInFolder(dest);
        }
    }

    private void ReportSaveProblem(string message)
    {
        if (IsCollageMode)
        {
            ErrorMessage = message;
            return;
        }
        Settings.Process.ExportStatus = message;
        Settings.EditTab = 2;
    }

    private string ResolveSaveFolder()
    {
        if (!string.IsNullOrEmpty(Settings.SaveFolder) && Directory.Exists(Settings.SaveFolder)) return Settings.SaveFolder;
        var def = SuggestedFileName.DefaultOutputFolder();
        Settings.SaveFolder = def;
        return def;
    }

    [ObservableProperty] private bool   _isToastVisible;
    [ObservableProperty] private string _toastTitle = "";
    [ObservableProperty] private string _toastPathText = "";

    private void ShowSavedToast(string savedPath)
    {
        _toastPath = savedPath;
        var mb = new FileInfo(savedPath).Length / (1024.0 * 1024.0);
        ToastTitle = Loc.F("Saved · {0:0.0} MB", mb);
        ToastPathText = savedPath;
        IsToastVisible = true;

        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer!.Stop();
            IsToastVisible = false;
        };
        _toastTimer.Start();
    }

    [RelayCommand]
    private void DismissToast()
    {
        _toastTimer?.Stop();
        IsToastVisible = false;
    }

    [RelayCommand]
    private void ShowInFolder()
    {
        RevealInFolder(_toastPath);
        DismissToast();
    }

    internal static void RevealInFolder(string? path)
    {
        if (path == null || !File.Exists(path)) return;
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS())
                Process.Start(new ProcessStartInfo("open", new[] { "-R", path }));
            else
                Process.Start(new ProcessStartInfo("xdg-open", new[] { Path.GetDirectoryName(path)! }));
        }
        catch { }
    }

    private bool CanSavePng() =>
        (IsCollageMode ? CollageItems.Count > 0 : SelectedFile != null) && !IsGenerating && !IsBatchActive;

    private async Task GeneratePaletteAsync(FileEntry? entry, bool keepPrevious = false)
    {
        var token = _cards.Begin();

        ErrorMessage    = null;
        if (!keepPrevious || entry == null)
        {
            OriginalBitmap  = null;
            PaletteBitmap   = null;
            FileInfoText    = null;
            OutputSizeText  = null;
            _cards.Forget();
            IsComparingToOriginal = false;
        }
        SavePngAsync2Command.NotifyCanExecuteChanged();
        RegenerateCommand.NotifyCanExecuteChanged();

        if (entry == null) return;

        IsGenerating = true;
        try
        {
            var filePath = entry.FullPath;

            var working = await Task.Run(() => Services.FastDecode.LoadUpright(filePath), token);
            if (token.IsCancellationRequested) { working.Dispose(); return; }
            if (!keepPrevious || OriginalBitmap == null)
            {
                OriginalBitmap = Bitmaps.From(working);
                Settings.SourceWidth  = working.Width;
                Settings.SourceHeight = working.Height;
                FileInfoText = $"{entry.FileName}  ·  {working.Width}×{working.Height}";
            }

            var card = await _cards.RenderSingleAsync(working, filePath, Settings, halfSize: null, token);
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
                SavePngAsync2Command.NotifyCanExecuteChanged();
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveAll))]
    private async Task SaveAllAsync()
    {
        if (PickBatchFolderAsync == null || Files.Count == 0) return;

        var sourceFolder = Path.GetDirectoryName(Files[0].FullPath) ?? "";
        var defaultDir = _lastBatchDestFolder ?? Path.Combine(sourceFolder, "palettes");
        Directory.CreateDirectory(defaultDir);

        var destFolder = await PickBatchFolderAsync(defaultDir);
        if (destFolder == null) return;

        _lastBatchDestFolder = destFolder;
        await RunBatchAsync(destFolder);
    }

    private bool CanSaveAll() => Files.Count > 0 && !IsBatchActive && !IsCollageMode;

    [RelayCommand(CanExecute = nameof(CanCancelBatch))]
    private void CancelBatch()
    {
        BatchState = BatchExportState.Cancelling;
        _batchCts?.Cancel();
    }

    private bool CanCancelBatch() => BatchState == BatchExportState.Running && !_batchCancelGuardActive;
    [ObservableProperty] private bool _showBatchErrorDetails;

    [RelayCommand]
    private void ShowBatchErrors() => ShowBatchErrorDetails = !ShowBatchErrorDetails;

    private DateTime _batchStartedAt;
    [ObservableProperty] private string _batchEtaText = "";

    public string BatchHeadline => Loc.F("Exporting {0} of {1}", Math.Min(BatchProcessed + 1, Math.Max(BatchTotal, 1)), BatchTotal);

    private void UpdateBatchEta()
    {
        OnPropertyChanged(nameof(BatchHeadline));
        if (BatchProcessed <= 0 || BatchProcessed >= BatchTotal) { BatchEtaText = ""; return; }
        var perItem = (DateTime.UtcNow - _batchStartedAt).TotalSeconds / BatchProcessed;
        var left = (int)Math.Ceiling(perItem * (BatchTotal - BatchProcessed));
        BatchEtaText = left >= 90 ? Loc.F("≈ {0} min left", left / 60) : Loc.F("≈ {0} s left", Math.Max(left, 1));
    }

    private async Task RunBatchAsync(string destFolder)
    {
        _batchResultTimer?.Stop();

        var snapshot = Files.Select(f => f.FullPath).ToList();
        var exportedLookup = Files.ToDictionary(f => f.FullPath, f => f);
        var exportSettings = PaletteExportSettings.SnapshotFrom(Settings);
        var batchLook = Settings.CardLook;
        var batchAdjust = Settings.CardBatchAdjust;
        var batchMasks = Settings.CardMasks;
        _batchStartedAt = DateTime.UtcNow;
        BatchEtaText = "";

        _batchCts = new CancellationTokenSource();
        var cancelToken = _batchCts.Token;

        BatchErrors.Clear();
        ShowBatchErrorDetails = false;
        BatchTotal = snapshot.Count;
        BatchProcessed = 0;
        BatchCurrentFileName = snapshot.Count > 0 ? Path.GetFileName(snapshot[0]) : null;
        _batchCancelGuardActive = true;
        BatchState = BatchExportState.Running;
        StartCancelGuard();

        int saved = 0, failed = 0, overwritten = 0, processed = 0;
        bool diskFull = false;

        bool ai = AiDenoiser.Current != null && (batchAdjust is { HasAiDenoise: true } || batchLook is { AiDenoise: > 0f });
        var renderToken = ai ? cancelToken : CancellationToken.None;
        using var awake = ai ? ScreenAwake.Hold() : null;
        var degree = ai ? 1 : Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        using var gate = new SemaphoreSlim(degree);
        var tasks = new List<Task>();
        var taken = new HashSet<string>();

        foreach (var sourcePath in snapshot)
        {
            if (cancelToken.IsCancellationRequested) break;

            try { await gate.WaitAsync(cancelToken); }
            catch (OperationCanceledException) { break; }

            var fileName = Path.GetFileName(sourcePath);
            var destPath = PhSpectre.Services.SafeFiles.Unused(destFolder,
                Path.GetFileNameWithoutExtension(sourcePath) + SuggestedFileName.ModeSuffix(exportSettings.Mode)
                + exportSettings.FileExtension, taken, avoidExisting: false);
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    bool existed = File.Exists(destPath);

                    await PaletteExportService.ExportFileAsync(sourcePath, destPath, exportSettings, batchAdjust, batchLook, batchMasks, renderToken);

                    var exportedEntry = exportedLookup.GetValueOrDefault(sourcePath);
                    if (exportedEntry != null) await Dispatcher.UIThread.InvokeAsync(() => exportedEntry.IsExported = true);

                    Interlocked.Increment(ref saved);
                    if (existed) Interlocked.Increment(ref overwritten);
                }
                catch (OperationCanceledException) when (cancelToken.IsCancellationRequested) { }
                catch (IOException ex) when (IsDiskFull(ex))
                {
                    Interlocked.Increment(ref failed);
                    diskFull = true;
                    _batchCts?.Cancel();
                    AppLogger.LogError($"Batch export failed (disk full): {fileName}", ex);
                    await Dispatcher.UIThread.InvokeAsync(() => BatchErrors.Add(new BatchExportError(fileName, ex.Message)));
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref failed);
                    AppLogger.LogError($"Batch export failed: {fileName}", ex);
                    await Dispatcher.UIThread.InvokeAsync(() => BatchErrors.Add(new BatchExportError(fileName, ex.Message)));
                }
                finally
                {
                    int done = Interlocked.Increment(ref processed);
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (done > BatchProcessed) BatchProcessed = done;
                        UpdateBatchEta();
                        BatchCurrentFileName = fileName;
                    });
                    gate.Release();
                }
            }));
        }

        await Task.WhenAll(tasks);

        BatchCurrentFileName = null;

        if (diskFull)
        {
            BatchResultText = Loc.F("Stopped — disk full · saved {0} of {1}", saved, snapshot.Count);
            BatchState = BatchExportState.Finished;
        }
        else if (cancelToken.IsCancellationRequested)
        {
            BatchResultText = Loc.F("Cancelled · saved {0} of {1}", saved, snapshot.Count);
            BatchState = BatchExportState.Cancelled;
        }
        else
        {
            var overwriteNote = overwritten > 0 ? Loc.F(", overwritten: {0}", overwritten) : "";
            BatchResultText = failed > 0
                ? Loc.F("Saved {0} of {1} · {2} failed{3}", saved, snapshot.Count, failed, overwriteNote)
                : Loc.F("Saved {0} of {1}{2}", saved, snapshot.Count, overwriteNote);
            BatchState = BatchExportState.Finished;
        }

        _batchCancelGuardTimer?.Stop();

        _batchResultTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _batchResultTimer.Tick += (_, _) =>
        {
            _batchResultTimer!.Stop();
            BatchState = BatchExportState.Idle;
        };
        _batchResultTimer.Start();
    }

    private void StartCancelGuard()
    {
        _batchCancelGuardActive = true;
        CancelBatchCommand.NotifyCanExecuteChanged();
        _batchCancelGuardTimer?.Stop();
        _batchCancelGuardTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _batchCancelGuardTimer.Tick += (_, _) =>
        {
            _batchCancelGuardTimer!.Stop();
            _batchCancelGuardActive = false;
            CancelBatchCommand.NotifyCanExecuteChanged();
        };
        _batchCancelGuardTimer.Start();
    }

    private static bool IsDiskFull(IOException ex) => (ex.HResult & 0xFFFF) is 39 or 112;
}
