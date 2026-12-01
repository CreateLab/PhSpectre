using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::Avalonia.Media.Imaging;
using PhSpectre.Avalonia.ViewModels;
using PhSpectre.Models;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Avalonia.Services;

internal sealed record CardOutput(string Path, string SizeText);

internal sealed class CardRenderController
{
    private CancellationTokenSource? _cts;
    private (CardRenderKey Key, string Path)? _single, _collage;

    public string? CurrentPath { get; private set; }
    public string Extension { get; private set; } = ".png";

    public CancellationToken Begin()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        return _cts.Token;
    }

    public void Cancel() => _cts?.Cancel();

    public void Forget() => CurrentPath = null;

    public bool IsSingleCurrent(string source, SettingsViewModel settings) =>
        _single is { } last && last.Key == CardRenderKey.From(source, settings);

    public async Task<CardOutput> RenderSingleAsync(Image<Rgb24> photo, string source, SettingsViewModel settings,
        bool? halfSize, CancellationToken token)
    {
        Image<Rgb24>? working = photo;
        try
        {
            Extension = settings.FileExtension;
            var key = CardRenderKey.From(source, settings);
            if (Cached(_single, key) is { } hit) return hit;

            var job = CardJob.From(key, settings, halfSize);
            var file = NewFile();
            var upright = working;
            working = null;
            await RenderAsync(upright, job, file, token);

            _single = (key, file);
            return Show(file, job.Export.Format);
        }
        finally { working?.Dispose(); }
    }

    // The preview may come from a downscaled copy; a saved card is built from the file itself.
    public async Task<CardOutput> RenderFullAsync(string source, SettingsViewModel settings, CancellationToken token)
    {
        var job = CardJob.From(CardRenderKey.From(source, settings), settings, halfSize: false);
        var file = CardTempFiles.New(settings.FileExtension, new[] { CurrentPath, _single?.Path, _collage?.Path });
        var photo = await Task.Run(() => PaletteExportService.LoadFull(source), token);
        await RenderAsync(photo, job, file, token);
        return new CardOutput(file, SizeText(file, job.Export.Format));
    }

    private static async Task RenderAsync(Image<Rgb24> upright, CardJob job, string file, CancellationToken token)
    {
        using var picture = await Task.Run(() => PhotoPipeline.Develop(upright, job.Adjust, job.Look, ct: token, masks: job.Masks));
        token.ThrowIfCancellationRequested();

        var metadata = job.Key.Metadata;
        if (job.Recipe is { } recipe)
            await Task.Run(() => PaletteExportService.RenderRecipeCard(picture, recipe, file, job.Export, metadata,
                job.Export.BuildQrRenderOptions(metadata, recipe)), token);
        else
            await PaletteExportService.ExportAsync(picture, file, job.Export, token, metadata, job.Key.Recipe);
        token.ThrowIfCancellationRequested();
    }

    private sealed record CardJob(CardRenderKey Key, PaletteExportSettings Export, PhSpectre.Models.FilmRecipe? Recipe,
        PhotoAdjust? Adjust, PhSpectre.ColorGrading.GradeStack? Look, PhSpectre.Masking.MaskSet? Masks)
    {
        public static CardJob From(CardRenderKey key, SettingsViewModel settings, bool? halfSize) => new(key,
            halfSize is { } half ? key.Settings with { HalfSize = half } : key.Settings,
            settings.ExportMode == ExportMode.Recipe ? key.Recipe : null,
            settings.CardAdjust, settings.CardLook, settings.CardMasks);
    }

    public async Task<CardOutput> RenderCollageAsync(IReadOnlyList<string> sources, SettingsViewModel settings,
        CancellationToken token)
    {
        Extension = settings.FileExtension;
        var key = CardRenderKey.From(string.Join("\n", sources), settings) with { Look = "" };
        if (Cached(_collage, key) is { } hit) return hit;

        var file = NewFile();
        await PaletteExportService.ExportCollageAsync(sources, file, key.Settings, token,
            metadataOverride: key.Metadata, recipe: key.Recipe);
        token.ThrowIfCancellationRequested();

        _collage = (key, file);
        return Show(file, key.Settings.Format);
    }

    public async Task<Bitmap> PreviewCollageAsync(IReadOnlyList<string> sources, SettingsViewModel settings,
        CancellationToken token)
    {
        var export = PaletteExportSettings.SnapshotFrom(settings);
        using var composed = await PaletteExportService.ComposeCollagePreviewAsync(sources, export, token);
        token.ThrowIfCancellationRequested();
        return Bitmaps.From(composed);
    }

    private CardOutput? Cached((CardRenderKey Key, string Path)? last, CardRenderKey key) =>
        last is { } l && l.Key == key && File.Exists(l.Path) ? Show(l.Path, key.Settings.Format) : null;

    private CardOutput Show(string file, OutputFormat format)
    {
        CurrentPath = file;
        return new CardOutput(file, SizeText(file, format));
    }

    private static string SizeText(string file, OutputFormat format) =>
        $"{new FileInfo(file).Length / 1_048_576.0:F1} MB {(format == OutputFormat.Jpeg ? "JPG" : "PNG")}";

    private string NewFile() =>
        CardTempFiles.New(Extension, new[] { CurrentPath, _single?.Path, _collage?.Path }.ToArray());
}
