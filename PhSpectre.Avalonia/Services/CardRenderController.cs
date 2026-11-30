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

            var export = halfSize is { } half ? key.Settings with { HalfSize = half } : key.Settings;
            var recipe = settings.ExportMode == ExportMode.Recipe ? key.Recipe : null;

            var adjust = settings.CardAdjust;
            var look = settings.CardLook;
            var masks = settings.CardMasks;
            var upright = working;
            working = null;
            working = await Task.Run(() => PhotoPipeline.Develop(upright, adjust, look, ct: token, masks: masks));
            token.ThrowIfCancellationRequested();

            var file = NewFile();
            var picture = working;
            if (recipe != null)
                await Task.Run(() => PaletteExportService.RenderRecipeCard(picture, recipe, file, export, key.Metadata,
                    export.BuildQrRenderOptions(key.Metadata, recipe)), token);
            else
                await PaletteExportService.ExportAsync(picture, file, export, token, key.Metadata, key.Recipe);
            token.ThrowIfCancellationRequested();

            _single = (key, file);
            return Show(file, export.Format);
        }
        finally { working?.Dispose(); }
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
        var megabytes = new FileInfo(file).Length / 1_048_576.0;
        return new CardOutput(file, $"{megabytes:F1} MB {(format == OutputFormat.Jpeg ? "JPG" : "PNG")}");
    }

    private string NewFile() =>
        CardTempFiles.New(Extension, new[] { CurrentPath, _single?.Path, _collage?.Path }.ToArray());
}
