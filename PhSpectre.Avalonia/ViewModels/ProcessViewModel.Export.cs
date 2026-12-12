using PhSpectre.Localization;
using PhSpectre.Avalonia.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.ColorGrading;
using PhSpectre.Masking;
using PhSpectre.Rendering;
using PhSpectre.Services;
using PhSpectre.Services.Raw;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    [ObservableProperty] private bool _isExporting;
    [ObservableProperty] private string _exportStatus = "";
    public bool HasExportStatus => ExportStatus.Length > 0;
    partial void OnExportStatusChanged(string value) => OnPropertyChanged(nameof(HasExportStatus));
    [ObservableProperty] private int _exportFormatIndex;
    [ObservableProperty] private double _exportQuality = 95;
    public bool ExportIsJpeg => ExportFormatIndex == 0;
    public string ExportButtonText => ExportFormatIndex == 1 ? Loc.T("Export PNG") : Loc.T("Export JPEG");
    public string ExportQualityText => $"{(int)Math.Round(ExportQuality)}";
    partial void OnExportFormatIndexChanged(int value)
    {
        _settings.OutputFormat = value == 1 ? PhSpectre.Rendering.OutputFormat.Png : PhSpectre.Rendering.OutputFormat.Jpeg;
        OnPropertyChanged(nameof(ExportIsJpeg)); OnPropertyChanged(nameof(ExportButtonText));
        OnPropertyChanged(nameof(SuggestedExportName));
    }
    partial void OnExportQualityChanged(double value) { PhSpectre.Rendering.ExportDefaults.JpegQuality = (int)Math.Round(value); OnPropertyChanged(nameof(ExportQualityText)); }
    public bool CanExport => HasPhoto && !IsExporting;
    partial void OnIsExportingChanged(bool value) { OnPropertyChanged(nameof(CanExport)); OnPropertyChanged(nameof(CanExportAll)); }

    public string SuggestedExportName =>
        Path.GetFileNameWithoutExtension(PhotoName) + (HasLayers || FrameEnabled || FilmEnabled || CurrentAdjust() != null || ActiveMasks != null ? "_graded" : "") + (ExportFormatIndex == 1 ? ".png" : ".jpg");

    public string DefaultExportDir =>
        !string.IsNullOrEmpty(_settings.SaveFolder) && Directory.Exists(_settings.SaveFolder) ? _settings.SaveFolder
        : _loadedPath != null ? Path.GetDirectoryName(_loadedPath)! : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    private static Image<Rgb24> ApplyOutputSize(Image<Rgb24> img, PhSpectre.Rendering.ExportPreset preset, bool half)
    {
        (int W, int H)? canvas = preset switch
        {
            PhSpectre.Rendering.ExportPreset.Square => (1080, 1080),
            PhSpectre.Rendering.ExportPreset.InstagramPost => (1080, 1350),
            PhSpectre.Rendering.ExportPreset.Story => (1080, 1920),
            PhSpectre.Rendering.ExportPreset.TelegramLandscape => (1920, 1080),
            _ => null,
        };
        if (canvas is null && !half) return img;
        img.Mutate(x =>
        {
            if (canvas is { } c)
                x.Resize(new ResizeOptions { Size = new Size(c.W, c.H), Mode = ResizeMode.Pad, PadColor = SixLabors.ImageSharp.Color.Black });
            else x.Resize(Math.Max(1, img.Width / 2), Math.Max(1, img.Height / 2));
        });
        return img;
    }

    public int PhotoCount => _settings.PhotosProvider?.Invoke().Count ?? 0;
    public bool CanExportAll => PhotoCount > 1 && !IsExporting;

    public void RefreshPhotoCount()
    {
        OnPropertyChanged(nameof(PhotoCount)); OnPropertyChanged(nameof(CanExportAll)); OnPropertyChanged(nameof(ExportAllText));
        OnPropertyChanged(nameof(CanPasteAll)); OnPropertyChanged(nameof(PasteAllText));
    }
    public string ExportAllText => Loc.N(PhotoCount, "Export all {0} photo…", "Export all {0} photos…");

    public async Task ExportAllAsync(string folder, Func<string, string, Task<bool>>? gallery = null,
        IReadOnlyList<Models.FileEntry>? only = null,
        (PhSpectre.Rendering.ExportPreset Preset, bool Half, int? Quality)? size = null,
        Action<Models.FileEntry, string?, string?>? report = null)
    {
        var all = _settings.PhotosProvider?.Invoke().ToList() ?? [];
        var files = only?.ToList() ?? all;
        if (files.Count == 0 || IsExporting) return;
        CommitNow();
        var stack = BuildStack();
        var frame = CurrentFrame();
        var adjust = CurrentAdjustSettings() with { Quarter = 0, FlipHorizontal = false, FlipVertical = false, Straighten = 0, Zoom = 1, PanX = 0, PanY = 0, Distortion = 0, KeystoneV = 0, KeystoneH = 0, Profile = null };
        var masks = ActiveMasks;
        var filmStyle = FilmEnabled ? CurrentFilmStyle() : null;
        var lookName = CurrentLookName();
        int quality = size?.Quality ?? (int)Math.Round(ExportQuality);
        var preset = size?.Preset ?? _settings.ExportPreset;
        bool half = size?.Half ?? (_settings.HalfSize && !_settings.IsMobile);
        bool png = ExportFormatIndex == 1;
        var watermark = _settings.Watermark;
        bool toSrgb = _settings.ExportSrgb;
        var current = Capture();
        var note = NoteTemplate(png, quality, preset, half);
        IsExporting = true;
        using var cancel = new CancellationTokenSource();
        _exportCancel = cancel;
        ExportProgress = 0;
        HasExportProgress = true;
        int done = 0, failed = 0;
        bool skippedAi = false, skippedMasks = false;
        IDisposable? awake = null;
        try
        {
            ExportStatus = Loc.T("Preparing…");
            var keys = await Task.Run(() => files.Select(f => PhotoEditStore.KeyFor(f.FullPath, f.FileName)).ToList());
            var plans = keys.Select(k => Edits.Get(k) is { } own ? PlanFor(own) : (Stack: stack, Frame: frame, Adjust: adjust, Masks: masks)).ToList();
            if (gallery != null) folder = Path.Combine(Path.GetTempPath(), "phspectre-export");
            Directory.CreateDirectory(folder);
            var taken = new HashSet<string>();
            foreach (var f in files)
            {
                if (cancel.IsCancellationRequested) break;
                var plan = plans[done + failed];
                ExportStatus = Loc.F("Saving {0} of {1}…", done + failed + 1, files.Count);
                var dest = PhSpectre.Services.SafeFiles.Unused(folder,
                    Path.GetFileNameWithoutExtension(f.FileName) + "_graded" + (png ? ".png" : ".jpg"), taken,
                    avoidExisting: gallery == null);
                int at = done + failed;
                var progress = new Progress<double>(v => { if (IsExporting && at == done + failed) ExportProgress = (at + v) / files.Count; });
                bool ai = AiStrength(plan.Adjust, plan.Stack) > 0f && AiDenoiser.Current != null;
                if (ai) awake ??= ScreenAwake.Hold();
                int number = Math.Max(0, all.IndexOf(f));
                var fileNote = note == null ? null : NoteFor(note, f.FullPath, Edits.Get(keys[at]) ?? current, plan.Adjust, plan.Stack, plan.Masks);
                try
                {
                    await Task.Run(() =>
                    {
                        var film = filmStyle == null ? null
                            : new FilmLayer(filmStyle, PaletteImageRenderer.ReadMetadata(f.FullPath), number + 1, lookName, FrameLabelFor(f.FullPath, number));
                        using var final = RenderAll(Services.FastDecode.LoadUpright(f.FullPath), plan.Stack, plan.Frame, film, plan.Adjust,
                            plan.Masks, progress, cancel.Token);
                        ApplyOutputSize(final, preset, half);
                        WatermarkRenderer.Apply(final, watermark);
                        PhSpectre.Services.ExportMetadata.Carry(f.FullPath, final, toSrgb, AfterRender(fileNote));
                        if (png) final.SaveAsPng(dest);
                        else final.SaveAsJpeg(dest, new JpegEncoder { Quality = quality });
                    });
                    if (gallery != null)
                    {
                        try { if (!await gallery(dest, Path.GetFileName(dest))) throw new IOException(Loc.T("gallery refused the file")); }
                        finally { try { File.Delete(dest); } catch { } }
                    }
                    done++;
                    report?.Invoke(f, dest, null);
                    skippedAi |= ai && !ShowAiDenoise;
                    skippedMasks |= LacksModel(plan.Masks);
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { break; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnknownImageFormatException
                                               or InvalidImageContentException or AiDenoiseException || gallery != null)
                {
                    AppLogger.LogError($"Export failed: {f.FileName}", ex);
                    failed++;
                    report?.Invoke(f, null, ex.Message);
                }
                ExportProgress = (double)(done + failed) / files.Count;
            }
            ExportStatus = cancel.IsCancellationRequested && done + failed < files.Count
                ? Loc.F("Cancelled · saved {0} of {1}", done, files.Count)
                : failed == 0 ? Loc.N(done, "Saved {0} photo.", "Saved {0} photos.") : Loc.F("Saved {0}, {1} failed.", done, failed);
            if (skippedAi) ExportStatus += " " + Loc.T("AI denoise isn't available on this device.");
            if (skippedMasks) ExportStatus += " " + Loc.T("Some AI masks could not be applied.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ExportStatus = Loc.F("Couldn't save: {0}", ex.Message);
        }
        finally { awake?.Dispose(); _exportCancel = null; HasExportProgress = false; IsExporting = false; }
    }

    private ExportSettingsNote? NoteTemplate(bool png, int quality, PhSpectre.Rendering.ExportPreset preset, bool half) =>
        !_settings.WriteExportSettings ? null : new ExportSettingsNote(AppVersionInfo.DisplayVersion,
            OperatingSystem.IsAndroid() ? "Android" : OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux",
            new PhotoAdjust(), [], null, false, 0, png ? "PNG" : "JPEG", png ? null : quality, half ? "Half" : preset.ToString());

    private ExportSettingsNote NoteFor(ExportSettingsNote template, string path, PhotoEdit edit, PhotoAdjust adjust,
        GradeStack stack, MaskSet? masks)
    {
        var looks = new List<ExportedLook>();
        foreach (var (id, on, strength) in new[]
                 {
                     (edit.SavedId, edit.SavedOn, edit.SavedStrength),
                     (edit.PresetId, edit.PresetOn, edit.PresetStrength),
                     (edit.LutId, edit.LutOn, edit.LutStrength),
                 })
            if (on && id != null && Grades.Entries.FirstOrDefault(e => e.Id == id) is { } entry)
                looks.Add(new ExportedLook(entry.Name, strength));
        return template with
        {
            Adjust = adjust with { AiDenoise = AiStrength(adjust, stack) },
            Looks = looks,
            RawDevelop = RawImageFormat.IsRawPath(path) ? RawDevelopment.Enabled && RawDevelopment.IsAvailable : null,
            Masks = masks?.Items.Count(m => m.IsActive) ?? 0,
        };
    }

    // Asked after rendering: the denoiser can drop out during the export.
    private static ExportSettingsNote? AfterRender(ExportSettingsNote? note) =>
        note == null ? null : note with { AiDenoised = note.Adjust.AiDenoise > 0f && AiDenoiser.Current?.State == AiDenoiseState.Available };

    private (GradeStack Stack, PhotoFrame? Frame, PhotoAdjust Adjust, MaskSet? Masks) PlanFor(PhotoEdit edit) =>
        (StackOf(edit), edit.FrameOn ? edit.Frame : null, edit.Adjust, edit.Masks);

    private static bool LacksModel(MaskSet? masks) =>
        masks?.Items.Any(m => m.IsActive && !m.Components.All(MaskSources.CanRun)) == true;

    private CancellationTokenSource? _exportCancel;
    [ObservableProperty] private bool _hasExportProgress;
    [ObservableProperty] private double _exportProgress;

    [RelayCommand]
    private void CancelExport() => _exportCancel?.Cancel();

    public async Task<bool> ExportCardsAsync(IReadOnlyList<Models.FileEntry> files,
        Func<Models.FileEntry, CancellationToken, Task> export)
    {
        if (files.Count == 0 || IsExporting) return false;
        using var cancel = new CancellationTokenSource();
        _exportCancel = cancel;
        IsExporting = true;
        ExportProgress = 0;
        HasExportProgress = files.Count > 1;
        int done = 0, failed = 0;
        string error = "";
        using var awake = ScreenAwake.Hold();
        try
        {
            foreach (var file in files)
            {
                if (cancel.IsCancellationRequested) break;
                ExportStatus = files.Count > 1 ? Loc.F("Saving {0} of {1}…", done + failed + 1, files.Count) : Loc.T("Saving…");
                try
                {
                    await export(file, cancel.Token);
                    done++;
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    AppLogger.LogError($"Card export failed: {file.FileName}", ex);
                    error = ex.Message;
                    failed++;
                }
                ExportProgress = (double)(done + failed) / files.Count;
            }
            ExportStatus = cancel.IsCancellationRequested && done + failed < files.Count
                ? Loc.F("Cancelled · saved {0} of {1}", done, files.Count)
                : failed == 0 ? Loc.N(done, "Saved {0} photo.", "Saved {0} photos.")
                : files.Count == 1 ? Loc.F("Couldn't save: {0}", error) : Loc.F("Saved {0}, {1} failed.", done, failed);
            return done == files.Count;
        }
        finally { _exportCancel = null; HasExportProgress = false; IsExporting = false; }
    }

    internal Func<Image<Rgb24>>? PrepareFullRender()
    {
        var src = _loadedPath;
        if (src == null) return null;
        var stack = BuildStack();
        var frame = CurrentFrame();
        var film = CurrentFilm(src, useSettingsMetadata: true);
        var adjust = CurrentAdjust();
        var masks = ActiveMasks;
        return () => RenderAll(Services.FastDecode.LoadUpright(src), stack, frame, film, adjust, masks);
    }

    internal string? LoadedPath => _loadedPath;

    internal sealed record ExportPlan(Action<IProgress<double>?, CancellationToken> Write, bool Ai, MaskSet? Masks);

    internal ExportPlan PlanExport(string src, string outPath, (PhSpectre.Rendering.ExportPreset Preset, bool Half, int? Quality)? size)
    {
        var stack = BuildStack();
        var frame = CurrentFrame();
        var film = CurrentFilm(src, useSettingsMetadata: true);
        var adjust = CurrentAdjust();
        var masks = ActiveMasks;
        int quality = size?.Quality ?? (int)Math.Round(ExportQuality);
        var preset = size?.Preset ?? _settings.ExportPreset;
        bool half = size?.Half ?? (_settings.HalfSize && !_settings.IsMobile);
        var watermark = _settings.Watermark;
        bool toSrgb = _settings.ExportSrgb;
        bool png = Path.GetExtension(outPath).Equals(".png", StringComparison.OrdinalIgnoreCase);
        var note = NoteTemplate(png, quality, preset, half) is { } template
            ? NoteFor(template, src, Capture(), CurrentAdjustSettings(), stack, masks)
            : null;
        return new ExportPlan((progress, ct) =>
        {
            var img = Services.FastDecode.LoadUpright(src);
            using var final = RenderAll(img, stack, frame, film, adjust, masks, progress, ct);
            ApplyOutputSize(final, preset, half);
            WatermarkRenderer.Apply(final, watermark);
            PhSpectre.Services.ExportMetadata.Carry(src, final, toSrgb, AfterRender(note));
            if (png)
                final.SaveAsPng(outPath);
            else
                final.SaveAsJpeg(outPath, new JpegEncoder { Quality = quality });
        }, AiStrength(adjust, stack) > 0f && AiDenoiser.Current != null, masks);
    }

    internal async Task<IReadOnlyList<Func<Image<Rgb24>>>> PrepareEditedAsync(IReadOnlyList<Models.FileEntry> files, int longSide)
    {
        CommitNow();
        var keys = await Task.Run(() => files.Select(f => PhotoEditStore.KeyFor(f.FullPath, f.FileName)).ToList());
        return files.Select((file, i) =>
        {
            (GradeStack Stack, PhotoFrame? Frame, PhotoAdjust Adjust, MaskSet? Masks)? plan =
                Edits.Get(keys[i]) is { } own ? PlanFor(own) : null;
            return (Func<Image<Rgb24>>)(() =>
            {
                var photo = Services.FastDecode.LoadUpright(file.FullPath);
                if (Math.Max(photo.Width, photo.Height) > longSide)
                    photo.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(longSide, longSide), Mode = ResizeMode.Max }));
                return plan is { } p ? RenderAll(photo, p.Stack, null, null, p.Adjust with { AiDenoise = 0 }, p.Masks) : photo;
            });
        }).ToList();
    }

    public async Task ExportAsync(string outPath, Func<string, string, Task<bool>>? gallery = null,
        (PhSpectre.Rendering.ExportPreset Preset, bool Half, int? Quality)? size = null)
    {
        var src = _loadedPath;
        if (src == null || IsExporting) return;
        if (string.Equals(Path.GetFullPath(outPath), Path.GetFullPath(src), StringComparison.OrdinalIgnoreCase))
        {
            ExportStatus = Loc.T("Pick a different file name: the original is never overwritten.");
            return;
        }
        var plan = PlanExport(src, outPath, size);
        IsExporting = true;
        ExportStatus = Loc.T("Saving…");
        bool ai = plan.Ai;
        using var cancel = new CancellationTokenSource();
        var progress = new Progress<double>(v => { if (IsExporting) ExportProgress = v; });
        if (ai)
        {
            _exportCancel = cancel;
            ExportProgress = 0;
            HasExportProgress = true;
        }
        using var awake = ai ? ScreenAwake.Hold() : null;
        try
        {
            await Task.Run(() => plan.Write(progress, cancel.Token));
            if (gallery != null)
            {
                var name = Path.GetFileName(outPath);
                try
                {
                    ExportStatus = await gallery(outPath, name) ? Loc.F("Saved {0} to Pictures/PhSpectre", name) : Loc.T("Couldn't save to the gallery.");
                }
                finally { try { File.Delete(outPath); } catch { } }
            }
            else ExportStatus = Loc.F("Saved {0}", Path.GetFileName(outPath));
            if (ai && !ShowAiDenoise) ExportStatus += " · " + Loc.T("AI denoise isn't available on this device.");
            if (LacksModel(plan.Masks)) ExportStatus += " · " + Loc.T("Some AI masks could not be applied.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            ExportStatus = Loc.T("Cancelled");
        }
        catch (AiDenoiseException ex)
        {
            AppLogger.LogError("AI denoise failed", ex);
            ExportStatus = Loc.F("Couldn't save: {0}", Loc.T("AI denoise failed."));
            OnPropertyChanged(nameof(ShowAiDenoise));
        }
        catch (Exception ex)
        {
            if (ex is not (IOException or UnauthorizedAccessException or UnknownImageFormatException or InvalidImageContentException))
                AppLogger.LogError("Export failed", ex);
            ExportStatus = Loc.F("Couldn't save: {0}", ex.Message);
        }
        finally { _exportCancel = null; HasExportProgress = false; IsExporting = false; }
    }
}
