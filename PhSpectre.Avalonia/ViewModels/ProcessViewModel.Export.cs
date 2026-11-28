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

// Export of one photo or of all of them.
public partial class ProcessViewModel
{
    [ObservableProperty] private bool _isExporting;
    [ObservableProperty] private string _exportStatus = "";
    public bool HasExportStatus => ExportStatus.Length > 0;
    partial void OnExportStatusChanged(string value) => OnPropertyChanged(nameof(HasExportStatus));
    [ObservableProperty] private int _exportFormatIndex; // 0 JPEG, 1 PNG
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
        Path.GetFileNameWithoutExtension(PhotoName) + (HasLayers || FrameEnabled || FilmEnabled || CurrentAdjust() != null ? "_graded" : "") + (ExportFormatIndex == 1 ? ".png" : ".jpg");

    // The Save to folder, else next to the photo.
    public string DefaultExportDir =>
        !string.IsNullOrEmpty(_settings.SaveFolder) && Directory.Exists(_settings.SaveFolder) ? _settings.SaveFolder
        : _loadedPath != null ? Path.GetDirectoryName(_loadedPath)! : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    // Same size choices as for cards.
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

    // Export all: the current Look and Border on every photo of the folder
    public int PhotoCount => _settings.PhotosProvider?.Invoke().Count ?? 0;
    public bool CanExportAll => PhotoCount > 1 && !IsExporting;
    public string ExportAllText => Loc.N(PhotoCount, "Export all {0} photo…", "Export all {0} photos…");

    // On mobile `gallery` receives each file instead of a folder.
    public async Task ExportAllAsync(string folder, Func<string, string, Task<bool>>? gallery = null)
    {
        var files = _settings.PhotosProvider?.Invoke().ToList();
        if (files == null || files.Count == 0 || IsExporting) return;
        CommitNow();
        var stack = BuildStack();
        var frame = CurrentFrame();
        // For a photo without edits of its own. Rotation, zoom and position belong to one photo; ratio and exposure
        // apply to all.
        var adjust = CurrentAdjustSettings() with { Quarter = 0, Straighten = 0, Zoom = 1, PanX = 0, PanY = 0 };
        var filmStyle = FilmEnabled ? CurrentFilmStyle() : null;
        var lookName = CurrentLookName();
        int quality = (int)Math.Round(ExportQuality);
        var preset = _settings.ExportPreset; bool half = _settings.HalfSize && !_settings.IsMobile;
        bool png = ExportFormatIndex == 1;
        IsExporting = true;
        using var cancel = new CancellationTokenSource();
        _exportCancel = cancel;
        ExportProgress = 0;
        IsExportingAll = true;
        int done = 0, failed = 0;
        try
        {
            ExportStatus = Loc.T("Preparing…");
            // Read before the first file is written, so changes made meanwhile do not mix in.
            var keys = await Task.Run(() => files.Select(f => PhotoEditStore.KeyFor(f.FullPath, f.FileName)).ToList());
            var plans = keys.Select(k => Edits.Get(k) is { } own ? PlanFor(own) : (Stack: stack, Frame: frame, Adjust: adjust)).ToList();
            if (gallery != null) folder = Path.Combine(Path.GetTempPath(), "phspectre-export");
            Directory.CreateDirectory(folder);
            var taken = new HashSet<string>();
            foreach (var f in files)
            {
                if (cancel.IsCancellationRequested) break;
                var plan = plans[done + failed];
                ExportStatus = Loc.F("Saving {0} of {1}…", done + failed + 1, files.Count);
                // Nothing in the folder is overwritten: an earlier export may be one of the source photos. The
                // gallery's folder is a temporary one.
                var dest = PhSpectre.Services.SafeFiles.Unused(folder,
                    Path.GetFileNameWithoutExtension(f.FileName) + "_graded" + (png ? ".png" : ".jpg"), taken,
                    avoidExisting: gallery == null);
                try
                {
                    await Task.Run(() =>
                    {
                        var film = filmStyle == null ? null
                            : new FilmLayer(filmStyle, PaletteImageRenderer.ReadMetadata(f.FullPath), files.IndexOf(f) + 1, lookName, FrameLabelFor(f.FullPath, files.IndexOf(f)));
                        using var final = RenderAll(Services.FastDecode.LoadUpright(f.FullPath), plan.Stack, plan.Frame, film, plan.Adjust);
                        ApplyOutputSize(final, preset, half);
                        PhSpectre.Services.ExportMetadata.Carry(f.FullPath, final);
                        if (png) final.SaveAsPng(dest);
                        else final.SaveAsJpeg(dest, new JpegEncoder { Quality = quality });
                    });
                    if (gallery != null)
                    {
                        try { if (!await gallery(dest, Path.GetFileName(dest))) throw new IOException(Loc.T("gallery refused the file")); }
                        finally { try { File.Delete(dest); } catch { /* temp */ } }
                    }
                    done++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnknownImageFormatException
                                               or InvalidImageContentException || gallery != null)
                { failed++; }
                ExportProgress = (double)(done + failed) / files.Count;
            }
            ExportStatus = cancel.IsCancellationRequested && done + failed < files.Count
                ? Loc.F("Cancelled · saved {0} of {1}", done, files.Count)
                : failed == 0 ? Loc.N(done, "Saved {0} photo.", "Saved {0} photos.") : Loc.F("Saved {0}, {1} failed.", done, failed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ExportStatus = Loc.F("Couldn't save: {0}", ex.Message);
        }
        finally { _exportCancel = null; IsExportingAll = false; IsExporting = false; }
    }

    private (GradeStack Stack, PhotoFrame? Frame, PhotoAdjust Adjust) PlanFor(PhotoEdit edit) =>
        (StackOf(edit), edit.FrameOn ? edit.Frame : null, edit.Adjust);

    // Cancelling lets the photo being written finish.
    private CancellationTokenSource? _exportCancel;
    [ObservableProperty] private bool _isExportingAll;
    [ObservableProperty] private double _exportProgress;

    [RelayCommand]
    private void CancelExport() => _exportCancel?.Cancel();

    // Grades the original at full size; the source is never modified.
    public async Task ExportAsync(string outPath, Func<string, string, Task<bool>>? gallery = null)
    {
        var src = _loadedPath;
        if (src == null) return;
        if (string.Equals(Path.GetFullPath(outPath), Path.GetFullPath(src), StringComparison.OrdinalIgnoreCase))
        {
            ExportStatus = Loc.T("Pick a different file name: the original is never overwritten.");
            return;
        }
        var stack = BuildStack();
        var frame = CurrentFrame();
        var film = CurrentFilm(src, useSettingsMetadata: true);
        var adjust = CurrentAdjust();
        int quality = (int)Math.Round(ExportQuality);
        var preset = _settings.ExportPreset; bool half = _settings.HalfSize && !_settings.IsMobile;
        IsExporting = true;
        ExportStatus = Loc.T("Saving…");
        try
        {
            await Task.Run(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var img = Services.FastDecode.LoadUpright(src);
                var (width, height) = (img.Width, img.Height);
                long tLoad = sw.ElapsedMilliseconds;
                using var final = RenderAll(img, stack, frame, film, adjust);
                ApplyOutputSize(final, preset, half);
                PhSpectre.Services.ExportMetadata.Carry(src, final);
                long tRender = sw.ElapsedMilliseconds;
                if (Path.GetExtension(outPath).Equals(".png", StringComparison.OrdinalIgnoreCase))
                    final.SaveAsPng(outPath);
                else
                    final.SaveAsJpeg(outPath, new JpegEncoder { Quality = quality });
                Services.AppLogger.LogInfo($"Export {width}x{height}: load {tLoad} ms, render {tRender - tLoad} ms, encode {sw.ElapsedMilliseconds - tRender} ms");
            });
            if (gallery != null)
            {
                var name = Path.GetFileName(outPath);
                try
                {
                    ExportStatus = await gallery(outPath, name) ? Loc.F("Saved {0} to Pictures/PhSpectre", name) : Loc.T("Couldn't save to the gallery.");
                }
                finally { try { File.Delete(outPath); } catch { /* temp */ } }
            }
            else ExportStatus = Loc.F("Saved {0}", Path.GetFileName(outPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnknownImageFormatException
                                       or InvalidImageContentException || gallery != null)
        {
            ExportStatus = Loc.F("Couldn't save: {0}", ex.Message);
        }
        finally { IsExporting = false; }
    }
}
