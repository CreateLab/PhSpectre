using PhSpectre.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Models;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public partial class SettingsViewModel
{
    private ProcessViewModel? _process;

    public void CommitPendingEdit() => _process?.CommitPending();
    public ProcessViewModel Process
    {
        get
        {
            if (_process != null) return _process;
            _process = new ProcessViewModel(this);
            _process.LookChanged += () => { OnPropertyChanged(nameof(CardLookKey)); EnforceFrameAvailability(); };
            return _process;
        }
    }

    [ObservableProperty] private int _editTab;
    [ObservableProperty] private FrameType _frameType = FrameType.None;
    [ObservableProperty] private string _frameNotice = "";

    public bool HasFrameNotice => FrameNotice.Length > 0;
    [RelayCommand] private void DismissFrameNotice() => FrameNotice = "";

    private bool _noticeFromLook;
    public bool CanUndoFrameSwitch => HasFrameNotice && _noticeFromLook;

    [RelayCommand]
    private void UndoFrameSwitch()
    {
        FrameNotice = "";
        if (_process?.UndoCommand.CanExecute(null) == true) _process.UndoCommand.Execute(null);
        ApplyFrameType(FrameType.RecipeCard);
    }
    partial void OnFrameNoticeChanged(string value) { OnPropertyChanged(nameof(HasFrameNotice)); OnPropertyChanged(nameof(CanUndoFrameSwitch)); }

    private bool IsCollageLike => ShowCollageOptions || ExportMode is ExportMode.Collage or ExportMode.CollageInfoOnly;
    public bool IsEditMode => !IsCameraMode && !IsStackMode && !IsCollageLike;
    public bool ShowMainArea => !IsCameraMode && !IsStackMode;

    private bool CardTypeSelected => FrameType is FrameType.Card or FrameType.RecipeCard;

    public bool IsProcessMode => IsEditMode && !(CardTypeSelected && EditTab != 0);

    public bool ShowCardBody => !IsCameraMode && !IsStackMode && !IsProcessMode;

    public bool FrameIsBorder => FrameType == FrameType.Border;
    public bool FrameIsFilm => FrameType == FrameType.Film;
    public bool ShowCardHint => !FrameIsBorder && !FrameIsFilm;
    public bool FrameIsCardType => CardTypeSelected;

    public bool ShowLegacyInspector => ShowCardBody && !IsEditMode;
    public bool ShowLegacyExport => ShowLegacyInspector && ActiveTab == InspectorTab.Export;

    public System.Windows.Input.ICommand? CardSaveCommand { get; set; }
    public System.Windows.Input.ICommand? CardSaveAllCommand { get; set; }
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private string _cardSaveAllText = "";
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private bool _cardCanSaveAll;

    public PhSpectre.ColorGrading.GradeStack? CardLook => FrameType == FrameType.Card && IsEditMode ? _process?.LookStack() : null;
    public PhSpectre.Rendering.PhotoAdjust? CardAdjust => IsEditMode && FrameType is FrameType.Card or FrameType.RecipeCard ? _process?.AdjustForCard() : null;
    public PhSpectre.Rendering.PhotoAdjust? CardBatchAdjust =>
        CardAdjust is { } a ? a with { Quarter = 0, FlipHorizontal = false, FlipVertical = false, Straighten = 0, Zoom = 1, PanX = 0, PanY = 0, Distortion = 0, KeystoneV = 0, KeystoneH = 0, Profile = null } : null;
    public PhSpectre.Masking.MaskSet? CardMasks => IsEditMode && FrameType is FrameType.Card or FrameType.RecipeCard ? _process?.MasksForCard() : null;
    public string CardLookKey => (CardLook == null ? "" : _process!.LookKey) + (CardAdjust is { } a ? "|" + a : "")
        + (CardMasks is { } m ? "|" + System.Text.Json.JsonSerializer.Serialize(m) : "");
    public bool IsRecipeCardType => FrameType == FrameType.RecipeCard;
    public bool EditIsLook => EditTab == 0;
    public bool EditIsFrame => EditTab == 1;
    public bool EditIsExport => EditTab == 2;

    partial void OnEditTabChanged(int value)
    {
        if (value != 0 && _process is { LookSection: not 0 } p) p.LookSection = 0;
        _process?.RaiseEditSection();
        RaiseLayoutChanged();
        if (IsProcessMode) Process.Refresh();
    }
    partial void OnFrameTypeChanged(FrameType value) { OnPropertyChanged(nameof(CardLookKey)); RaiseLayoutChanged(); }

    private void RaiseLayoutChanged()
    {
        OnPropertyChanged(nameof(TopModeIndex)); OnPropertyChanged(nameof(TopModeSelection));
        OnPropertyChanged(nameof(IsEditMode)); OnPropertyChanged(nameof(IsProcessMode)); OnPropertyChanged(nameof(ShowMainArea));
        OnPropertyChanged(nameof(ShowCardBody)); OnPropertyChanged(nameof(FrameIsBorder));
            OnPropertyChanged(nameof(FrameIsFilm));
            OnPropertyChanged(nameof(ShowCardHint));OnPropertyChanged(nameof(FrameIsCardType));
            OnPropertyChanged(nameof(ShowLegacyInspector)); OnPropertyChanged(nameof(ShowLegacyExport));
        OnPropertyChanged(nameof(IsRecipeCardType)); OnPropertyChanged(nameof(EditIsLook));
        OnPropertyChanged(nameof(EditIsFrame)); OnPropertyChanged(nameof(EditIsExport));
        OnPropertyChanged(nameof(FrameTypeIndex)); OnPropertyChanged(nameof(CardTabIndex));
            OnPropertyChanged(nameof(CardTopIndex)); OnPropertyChanged(nameof(CardShowsOptions));
            OnPropertyChanged(nameof(CardTabsVisible)); OnPropertyChanged(nameof(ShowRecipeCardReasonInFrame));
        RaiseFrameAvailability();
    }

    public bool RecipeCardAvailable => FrameAvailability.Check(FrameType.RecipeCard, HasRecipe, _process?.HasLook == true).Available;
    public string RecipeCardReason
    {
        get
        {
            var r = FrameAvailability.Check(FrameType.RecipeCard, HasRecipe, _process?.HasLook == true);
            return r.Available ? "" : Loc.F("Recipe card is unavailable: {0}", r.Reason);
        }
    }
    public bool ShowRecipeCardReason => !RecipeCardAvailable;

    private void RaiseFrameAvailability()
    {
        OnPropertyChanged(nameof(RecipeCardAvailable));
        OnPropertyChanged(nameof(RecipeCardReason));
        OnPropertyChanged(nameof(ShowRecipeCardReason)); OnPropertyChanged(nameof(ShowRecipeCardReasonInFrame));
    }

    private void EnforceFrameAvailability()
    {
        RaiseFrameAvailability();
        if (FrameType != FrameType.RecipeCard) return;
        var r = FrameAvailability.Check(FrameType.RecipeCard, HasRecipe, _process?.HasLook == true);
        if (r.Available) return;
        _noticeFromLook = _process?.HasLook == true;
        FrameNotice = _process?.HasLook == true
            ? Loc.T("Recipe card needs the original look, so the frame was switched to Card.")
            : Loc.T("This photo has no film recipe, so the frame was switched to Card.");
        ApplyFrameType(FrameType.Card);
    }

    public void ApplyFrameType(FrameType type)
    {
        var r = FrameAvailability.Check(type, HasRecipe, _process?.HasLook == true);
        if (!r.Available) { RaiseLayoutChanged(); return; }
        if (type == FrameType.RecipeCard) FrameNotice = "";
        Process.SetBorder(type == FrameType.Border);
        Process.SetFilm(type == FrameType.Film);
        FrameType = type;
        if (type == FrameType.Card) ApplyTopMode(0);
        else if (type == FrameType.RecipeCard) ApplyTopMode(1);
        if (type is FrameType.Card or FrameType.RecipeCard) { if (EditTab == 0) EditTab = 1; }
        RaiseLayoutChanged();
        if (IsProcessMode) Process.Refresh();
    }

    public int FrameTypeIndex
    {
        get => (int)FrameType;
        set
        {
            if (value < 0) { OnPropertyChanged(); return; }
            if (value != (int)FrameType) { FrameNotice = ""; ApplyFrameType((FrameType)value); }
            OnPropertyChanged();
        }
    }

    public bool CardShowsOptions => !(IsEditMode && ActiveTab == InspectorTab.Export);
    public bool CardTabsVisible => !IsRecipeEditorOpen && CardShowsOptions;
    public bool ShowRecipeCardReasonInFrame => ShowRecipeCardReason && CardShowsOptions;

    public int CardTabIndex
    {
        get => EditTab == 0 ? 0 : 1;
        set { if (value >= 0) EditTab = value == 0 ? 0 : 1; OnPropertyChanged(); }
    }

    public int CardTopIndex
    {
        get => EditTab == 0 ? 0 : ActiveTab == InspectorTab.Export ? 2 : 1;
        set
        {
            if (value < 0) return;
            if (value == 0) EditTab = 0;
            else { EditTab = 1; ActiveTab = value == 2 ? InspectorTab.Export : (ActiveTab == InspectorTab.Export ? InspectorTab.Style : ActiveTab); }
            OnPropertyChanged();
        }
    }

    public void NotifyPhotoChanged()
    {
        if (IsProcessMode) Process.Refresh();
        EnforceFrameAvailability();
    }
}
