using PhSpectre.Localization;
using System;
using System.Collections.Generic;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Avalonia.Models;
using PhSpectre.Avalonia.Services;
using PhSpectre.Models;

namespace PhSpectre.Avalonia.ViewModels;

public partial class SettingsViewModel
{
    private const int MaxSlotNameLength = 25;
    private RecipeLibraryViewModel? _library;
    private CameraDialogViewModel? _camera;
    private DispatcherTimer? _statusTimer;

    public RecipeLibraryViewModel Library => _library ??= new RecipeLibraryViewModel(this);
    public CameraDialogViewModel Camera => _camera ??= CreateCamera();

    public bool CloseCameraOverlay()
    {
        if (_camera is { SetupOpen: true }) { _camera.CloseSetup(); return true; }
        if (_camera is { IsOpen: true }) { _camera.CloseCommand.Execute(null); return true; }
        if (IsRecipeEditorOpen) { CancelRecipeEditorCommand.Execute(null); return true; }
        if (!IsCameraMode || _library == null) return false;
        if (_library.ShowSheet) { _library.CloseSheetCommand.Execute(null); return true; }
        if (_library.IsNarrow && _library.PhoneStep > 0) { _library.ChangeRecipeCommand.Execute(null); return true; }
        return false;
    }

    private CameraDialogViewModel CreateCamera()
    {
        var camera = new CameraDialogViewModel(this, SetRecipeStatus);
        camera.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(CameraDialogViewModel.SetupOpen)) return;
            OnPropertyChanged(nameof(TopModeIndex));
            OnPropertyChanged(nameof(TopModeSelection));
        };
        return camera;
    }

    [ObservableProperty] private bool _cameraExperimental;
    [ObservableProperty] private bool _showCollageTab;
    [ObservableProperty] private bool _showCameraTab;
    [ObservableProperty] private bool _showStackTab;
    [ObservableProperty] private int _restoreKeepLast = 20;

    [ObservableProperty] private string _recipeStatusText = "";

    public bool CameraSupported => CameraService.IsSupported;
    public bool ShowCameraMode => CameraSupported && ShowCameraTab;
    public bool ShowCollageMode => ShowCollageTab;
    public bool ShowStackMode => ShowStackTab;
    public bool ShowTopModes => ShowCollageMode || ShowCameraMode || ShowStackMode;
    public StackViewModel Stack => _stack ??= new StackViewModel(this);
    private StackViewModel? _stack;
    public bool HasRecipeStatus => RecipeStatusText.Length > 0;

    public MainWindowViewModel? Main { get; set; }
    public bool HasReview => Main != null;
    public Func<IReadOnlyList<FileEntry>>? PhotosProvider { get; set; }
    public Func<FileEntry?>? CurrentPhotoProvider { get; set; }
    public Action<FileEntry>? SelectPhotoAction { get; set; }
    public System.Windows.Input.ICommand? OpenPhotosCommand { get; set; }

    public int RestoreKeepIndex
    {
        get => RestoreKeepLast switch { 5 => 0, 20 => 1, _ => 2 };
        set => RestoreKeepLast = value switch { 0 => 5, 1 => 20, _ => 0 };
    }

    partial void OnCameraExperimentalChanged(bool value)
    {
        if (CameraSupported) Camera.SetEnabled(value);
        OnPropertyChanged(nameof(ShowCameraMode));
        if (!value) IsCameraMode = false;
        else if (Camera.SetupOpen)
        {
            Camera.CloseSetup();
            IsCameraMode = true;
        }
    }

    partial void OnShowCameraTabChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowCameraMode));
        OnPropertyChanged(nameof(ShowTopModes));
        if (!value && TopModeIndex == 2) SelectTopMode(0);
    }

    partial void OnShowStackTabChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowStackMode));
        OnPropertyChanged(nameof(ShowTopModes));
        if (!value && TopModeIndex == 3) SelectTopMode(0);
    }

    partial void OnShowCollageTabChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowCollageMode));
        OnPropertyChanged(nameof(ShowTopModes));
        if (!value && TopModeIndex == 1) SelectTopMode(0);
    }

    partial void OnRestoreKeepLastChanged(int value) => OnPropertyChanged(nameof(RestoreKeepIndex));

    partial void OnRecipeStatusTextChanged(string value) => OnPropertyChanged(nameof(HasRecipeStatus));

    public string SlotNameFor(FilmRecipe recipe)
    {
        var name = string.IsNullOrWhiteSpace(recipe.RecipeName) ? RecipeTitleText : recipe.RecipeName!;
        return name.Length > MaxSlotNameLength ? name[..MaxSlotNameLength] : name;
    }

    public void SetRecipeStatus(string text)
    {
        RecipeStatusText = text;
        _statusTimer?.Stop();
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer?.Stop();
            RecipeStatusText = "";
        };
        _statusTimer.Start();
    }

    [RelayCommand]
    private void SaveRecipeToLibrary()
    {
        if (DetectedRecipe is not { } recipe) return;
        var result = RecipeLibraryService.User.Add(recipe, null, PhSpectre.Recipes.RecipeOrigin.FromImage);
        SetRecipeStatus(result.Outcome == PhSpectre.Recipes.AddOutcome.Added
            ? Loc.F("Saved “{0}” to Saved recipes", result.Entry.Name)
            : Loc.F("Already saved as “{0}”", result.Entry.Name));
        _library?.Refresh();
    }
    [RelayCommand]
    private void OpenCamera()
    {
        if (!CameraSupported) return;
        if (!CameraExperimental) { Camera.OpenSetup(); return; }
        Library.UsePhoto();
        IsCameraMode = true;
    }
}
