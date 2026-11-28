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

// The Look library, its tiles and the layers: preset then LUT, or a look of the user's own.
public partial class ProcessViewModel
{
    public ObservableCollection<GradeItemViewModel> Items { get; } = [];
    public ObservableCollection<GradeGroup> Groups { get; } = [];
    [ObservableProperty] private int _libraryTab; // 0 All, 1 Favorites, 2 Presets, 3 LUTs
    [ObservableProperty] private string _searchText = "";
    private bool FavoritesOnly => LibraryTab == 1;
    [ObservableProperty] private string _importStatus = "";

    public bool HasItems => Items.Count > 0;
    public bool ShowLibraryEmpty => Items.Count == 0;
    public string LibraryEmptyText => SearchText.Length > 0 || FavoritesOnly
        ? Loc.T("Nothing matches.")
        : LibraryTab switch
        {
            2 => Loc.T("No presets yet. Import .xmp files."),
            3 => Loc.T("No LUTs yet. Import .cube files."),
            _ => Loc.T("No looks yet. Import presets (.xmp) or LUTs (.cube)."),
        };
    public bool HasImportStatus => ImportStatus.Length > 0;

    partial void OnLibraryTabChanged(int value) => RefreshLibrary();
    partial void OnSearchTextChanged(string value) => RefreshLibrary();
    partial void OnImportStatusChanged(string value) => OnPropertyChanged(nameof(HasImportStatus));

    private bool _libraryBuilt;
    public void RefreshLibrary()
    {
        GradeKind? kind = LibraryTab switch { 2 => GradeKind.Preset, 3 => GradeKind.Lut, _ => null };
        _libraryBuilt = true;
        Items.Clear();
        foreach (var e in Grades.Query(kind, SearchText, null, FavoritesOnly))
        {
            var item = new GradeItemViewModel(e, this)
            {
                IsActive = e.Id == ActiveId(e.Kind)
            };
            if (_thumbs.TryGetValue(ThumbKey(e.Id), out var tb)) item.Thumb = tb;
            Items.Add(item);
        }
        Groups.Clear();
        // Mixed tabs (All, Fav) split presets and LUTs into separate sections.
        bool mixed = kind == null;
        // Portrait looks come first.
        foreach (var g in Items.GroupBy(i => (Kind: mixed ? i.Entry.Kind : GradeKind.Preset,
                                              Cat: string.IsNullOrWhiteSpace(i.Entry.Category) ? "Imported" : i.Entry.Category))
                               .OrderBy(g => g.Key.Kind == GradeKind.Look ? 0 : g.Key.Cat == "Portrait" ? 1 : 2)
                               .ThenBy(g => g.Key.Kind).ThenBy(g => g.Key.Cat == "Imported" ? 1 : 0)
                               .ThenBy(g => g.Key.Cat, StringComparer.CurrentCultureIgnoreCase))
        {
            var category = g.Key.Cat == "Imported" ? Loc.T("Imported") : g.Key.Cat;
            string title = g.Key.Kind == GradeKind.Look && mixed ? Loc.T("My looks")
                : mixed ? $"{(g.Key.Kind == GradeKind.Preset ? Loc.T("Presets") : Loc.T("LUTs"))} · {category}" : category;
            Groups.Add(new GradeGroup(title, g.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList()));
        }
        OnPropertyChanged(nameof(HasItems)); OnPropertyChanged(nameof(ShowLibraryEmpty)); OnPropertyChanged(nameof(LibraryEmptyText));
        _ = FillThumbsAsync();
    }

    private const int ThumbLongSide = 180;
    private readonly Dictionary<string, Bitmap> _thumbs = [];
    private Image<Rgb24>? _thumbSource;
    private int _thumbGeneration;

    private string ThumbKey(string id) => $"{_loadedPath}|{id}";

    private async Task FillThumbsAsync()
    {
        int gen = ++_thumbGeneration;
        // Let the photo appear before the tiles compete for the CPU.
        await Task.Delay(250);
        if (gen != _thumbGeneration || _settings.EditTab != 0) return;
        var src = _thumbSource;
        if (src == null) return;
        // A few tiles at a time: the list fills sooner and the screen still gets its turn.
        foreach (var batch in Items.Where(i => i.Thumb == null).ToList().Chunk(Math.Clamp(Environment.ProcessorCount / 2, 1, 4)))
        {
            if (gen != _thumbGeneration) return;
            var tiles = batch.Select(item =>
            {
                _cache.TryGetValue(item.Entry.Id, out var cached);
                var entry = item.Entry;
                // Off the UI thread.
                return Task.Run(() =>
                {
                    try
                    {
                        var o = cached ?? Grades.Load(entry);
                        return (Bytes: (byte[]?)ThumbnailRenderer.Render(src, o), Loaded: (object?)o);
                    }
                    catch (Exception ex) when (ex is ObjectDisposedException or FormatException or IOException
                                                   or UnauthorizedAccessException or System.Text.DecoderFallbackException)
                    { return (null, null); }
                });
            }).ToList();
            var results = await Task.WhenAll(tiles);
            for (int i = 0; i < batch.Length; i++)
            {
                var (bytes, loaded) = results[i];
                if (loaded != null) _cache[batch[i].Entry.Id] = loaded;
                if (gen != _thumbGeneration || bytes == null) continue;
                using var ms = new MemoryStream(bytes);
                var bmp = new Bitmap(ms);
                _thumbs[ThumbKey(batch[i].Entry.Id)] = bmp;
                batch[i].Thumb = bmp;
            }
        }
    }

    private void ScheduleThumbs() { SyncThumbsToAdjust(); _ = FillThumbsAsync(); }

    // Tiles skip cleaning: it is invisible at their size.
    private PhotoAdjust? ThumbAdjust() => CurrentAdjustSettings().WithoutCleaning() is { IsNoOp: false } a ? a : null;

    private void ResetThumbs()
    {
        _thumbGeneration++;
        foreach (var item in Items) item.Thumb = null;
        foreach (var bitmap in _thumbs.Values) Services.Bitmaps.Retire(bitmap);
        _thumbs.Clear();
        var old = _thumbSource;
        _thumbSource = null;
        _thumbAdjustKey = AdjustKey;
        if (_source != null)
        {
            using var basis = ThumbAdjust()?.Render(_source);
            var from = basis ?? _source;
            int side = Math.Max(from.Width, from.Height);
            double k = Math.Min(1.0, (double)ThumbLongSide / side);
            _thumbSource = from.Clone(x => x.Resize(Math.Max(1, (int)(from.Width * k)), Math.Max(1, (int)(from.Height * k))));
        }
        old?.Dispose();
    }

    public void Import(IEnumerable<string> paths)
    {
        var results = Grades.ImportMany(paths, "");
        int ok = results.Count(r => r.Error == null);
        var errors = results.Where(r => r.Error != null).Select(r => $"{Path.GetFileName(r.Source)}: {r.Error}").ToList();
        var lines = new List<string>();
        if (ok > 0) lines.Add(Loc.F("Imported {0}.", ok));
        foreach (var r in results.Where(r => r.Entry is { Skipped.Count: > 0 }))
            lines.Add(Loc.F("“{0}”: not applied — {1}", r.Entry!.Name, string.Join(", ", r.Entry.Skipped)));
        lines.AddRange(errors.Take(5));
        if (errors.Count > 5) lines.Add(Loc.F("…and {0} more failed.", errors.Count - 5));
        ImportStatus = string.Join("\n", lines);
        // Show the tab holding the imports.
        var last = results.LastOrDefault(r => r.Entry != null)?.Entry;
        if (last != null && LibraryTab == 1) LibraryTab = 0;
        RefreshLibrary();
    }

    [RelayCommand] private void DismissImportStatus() => ImportStatus = "";

    [RelayCommand]
    private void ToggleFavorite(GradeItemViewModel item)
    {
        item.IsFavorite = !item.IsFavorite;
        Grades.SetFavorite(item.Entry.Id, item.IsFavorite);
        item.Entry.Favorite = item.IsFavorite;
        if (FavoritesOnly) RefreshLibrary();
    }

    [RelayCommand]
    private void DeleteItem(GradeItemViewModel item)
    {
        bool wasActive = item.IsActive;
        Grades.Delete(item.Entry.Id);
        _cache.Remove(item.Entry.Id);
        if (wasActive) ClearKind(item.Entry.Kind);
        RefreshLibrary();
    }

    [RelayCommand]
    private void UseItem(GradeItemViewModel item)
    {
        if (item.IsActive)
        {
            ClearKind(item.Entry.Kind);
            return;
        }
        if (!TryLoad(item.Entry, out var obj, out var err)) { ImportStatus = err; return; }
        // Each newly picked look starts at 100%.
        // A look of the user's own holds a preset and a LUT itself, so it takes the place of both layers.
        switch (item.Entry.Kind)
        {
            case GradeKind.Preset:
                RemoveSaved();
                _preset = (LrPreset)obj!; _presetEntry = item.Entry; PresetEnabled = true; PresetStrength = 100;
                break;
            case GradeKind.Lut:
                RemoveSaved();
                _lut = (CubeLut)obj!; _lutEntry = item.Entry; LutEnabled = true; LutStrength = 100;
                break;
            default:
                _preset = null; _presetEntry = null; _lut = null; _lutEntry = null;
                _saved = (SavedLook)obj!; _savedEntry = item.Entry; SavedEnabled = true; SavedStrength = 100;
                break;
        }
        Grades.MarkUsed(item.Entry.Id);
        LayersChanged();
        CommitNow();
        MarkActive();
    }

    private void MarkActive()
    {
        foreach (var item in Items)
            item.IsActive = item.Entry.Id == ActiveId(item.Entry.Kind);
    }

    private string? ActiveId(GradeKind kind) =>
        kind switch { GradeKind.Preset => _presetEntry?.Id, GradeKind.Lut => _lutEntry?.Id, _ => _savedEntry?.Id };

    private void ClearKind(GradeKind kind)
    {
        if (kind == GradeKind.Preset) ClearPreset(); else if (kind == GradeKind.Lut) ClearLut(); else ClearSaved();
    }

    private readonly Dictionary<string, object> _cache = [];

    private bool TryLoad(GradeEntry e, out object? obj, out string error)
    {
        obj = null; error = "";
        if (_cache.TryGetValue(e.Id, out obj)) return true;
        try
        {
            obj = Grades.Load(e);
            _cache[e.Id] = obj;
            return true;
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        {
            error = Loc.F("“{0}” can't be loaded: {1}", e.Name, ex.Message);
            return false;
        }
    }

    // Layers: preset, then LUT; the user's own look is in ProcessViewModel.SavedLooks.cs
    private LrPreset? _preset; private GradeEntry? _presetEntry;
    private CubeLut? _lut; private GradeEntry? _lutEntry;

    [ObservableProperty] private double _presetStrength = 100;
    [ObservableProperty] private bool _presetEnabled = true;
    [ObservableProperty] private double _lutStrength = 100;
    [ObservableProperty] private bool _lutEnabled = true;

    public bool HasPreset => _presetEntry != null;
    public bool HasLut => _lutEntry != null;
    public bool HasLayers => HasPreset || HasLut || HasSaved;
    public string PresetName => _presetEntry?.Name ?? "";
    public string LutName => _lutEntry?.Name ?? "";
    // From the loaded preset: the list saved at import may be outdated.
    public string SkippedText => _preset is { Skipped.Count: > 0 } preset
        ? Loc.T("Not applied:") + " " + string.Join(", ", preset.Skipped) : "";
    public bool HasSkipped => SkippedText.Length > 0;
    public string PresetStrengthText => $"{(int)Math.Round(PresetStrength)}%";
    public string LutStrengthText => $"{(int)Math.Round(LutStrength)}%";

    partial void OnPresetStrengthChanged(double value) { OnPropertyChanged(nameof(PresetStrengthText)); LayersChanged(commit: false); }
    partial void OnLutStrengthChanged(double value) { OnPropertyChanged(nameof(LutStrengthText)); LayersChanged(commit: false); }
    partial void OnPresetEnabledChanged(bool value) => LayersChanged();
    partial void OnLutEnabledChanged(bool value) => LayersChanged();

    [RelayCommand] private void ClearPreset() { _preset = null; _presetEntry = null; PresetStrength = 100; LayersChanged(); CommitNow(); MarkActive(); }
    [RelayCommand] private void ClearLut() { _lut = null; _lutEntry = null; LutStrength = 100; LayersChanged(); CommitNow(); MarkActive(); }

    /// <summary>Removes preset and LUT in one step.</summary>
    [RelayCommand]
    private void ClearLook()
    {
        _preset = null; _presetEntry = null; PresetStrength = 100;
        _lut = null; _lutEntry = null; LutStrength = 100;
        RemoveSaved();
        LayersChanged(); CommitNow(); MarkActive();
    }

    private void LayersChanged(bool commit = true)
    {
        OnPropertyChanged(nameof(HasPreset)); OnPropertyChanged(nameof(HasLut)); OnPropertyChanged(nameof(HasLayers));
        OnPropertyChanged(nameof(PresetName)); OnPropertyChanged(nameof(LutName));
        OnPropertyChanged(nameof(HasSaved)); OnPropertyChanged(nameof(SavedName)); OnPropertyChanged(nameof(CanSaveLook));
        OnPropertyChanged(nameof(SkippedText)); OnPropertyChanged(nameof(HasSkipped));
        OnPropertyChanged(nameof(Amount)); OnPropertyChanged(nameof(AmountText)); OnPropertyChanged(nameof(HasLook));
        LookChanged?.Invoke();
        if (_restoring) { ScheduleRender(); return; }
        if (commit) CommitNow(); else CommitSoon();
        ScheduleRender();
    }

    private GradeStack BuildStack() => new()
    {
        Preset = _preset, PresetStrength = (float)(PresetStrength / 100), PresetEnabled = PresetEnabled,
        Lut = _lut, LutStrength = (float)(LutStrength / 100), LutEnabled = LutEnabled,
        Saved = _saved, SavedStrength = (float)(SavedStrength / 100), SavedEnabled = SavedEnabled
    };
}
