using PhSpectre.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

public sealed record CollageRenderSettings(
    int? Colors,
    SamplingMode SamplingMode,
    bool ShowHex,
    bool HexBelow,
    MetaVerbosity MetaVerbosity,
    MetaStyle MetaStyle,
    Theme Theme,
    bool ShowSwatches,
    OutputFormat Format,
    ExportPreset ExportPreset,
    float LabelScale,
    float SwatchScale,
    bool ShowPercent,
    SwatchShape SwatchShape,
    SortOrder SortOrder,
    Color? CustomBackground,
    CompositionGuide CompositionGuide,
    Color GutterColor,
    int GutterThickness,
    int SourceMaxDimension = 2400,
    bool ComputeColors = true,
    QrRenderOptions? Qr = null)
{
    public string FileExtension => Format == OutputFormat.Jpeg ? ".jpg" : ".png";
}

public static class CollageService
{
    public static async Task RenderCollageAsync(
        IReadOnlyList<string> sourcePaths,
        string outputPath,
        CollageRenderSettings settings,
        CancellationToken cancellationToken,
        PaletteImageRenderer.PhotoMetadata? metadataOverride = null)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        if (sourcePaths.Count == 0)
            throw new ArgumentException("At least one photo is required.", nameof(sourcePaths));

        var metadata = metadataOverride ?? PaletteImageRenderer.ReadMetadata(sourcePaths[0]);

        var photos = await LoadSourcePhotosAsync(sourcePaths, settings.SourceMaxDimension, cancellationToken);
        try
        {
            double targetAspect = ExportAspect(settings.ExportPreset);
            var collageOptions = new CollageOptions(settings.GutterColor, settings.GutterThickness, targetAspect, settings.SourceMaxDimension);
            var composed = CollageComposer.Compose(photos, collageOptions);

            try
            {
                Models.ColorPalette palette;
                if (settings.ComputeColors)
                {
                    var weightedPhotos = photos
                        .Zip(composed.AreaWeights, (img, weight) => (Image: img, Weight: weight))
                        .ToList();

                    palette = await new PaletteExtractor().ExtractWeightedAsync(
                        weightedPhotos, settings.Colors, settings.SamplingMode, cancellationToken);
                }
                else
                {
                    palette = new Models.ColorPalette([new Models.ColorSwatch("#000000", (0, 0, 0), 1f)]);
                }

                cancellationToken.ThrowIfCancellationRequested();

                PaletteImageRenderer.Render(
                    composed.Image, palette, outputPath,
                    showHex:          settings.ShowHex,
                    metaVerbosity:    settings.MetaVerbosity,
                    metaStyle:        settings.MetaStyle,
                    theme:            settings.Theme,
                    hexBelow:         settings.HexBelow,
                    showSwatches:     settings.ShowSwatches,
                    format:           settings.Format,
                    exportPreset:     settings.ExportPreset,
                    metadataOverride: metadata,
                    labelScale:       settings.LabelScale,
                    swatchScale:      settings.SwatchScale,
                    showPercent:      settings.ShowPercent,
                    swatchShape:      settings.SwatchShape,
                    sortOrder:        settings.SortOrder,
                    customBackground: settings.CustomBackground,
                    compositionGuide: settings.CompositionGuide,
                    qr:               settings.Qr);
            }
            finally
            {
                composed.Image.Dispose();
            }
        }
        finally
        {
            foreach (var photo in photos) photo.Dispose();
        }
    }

    public static async Task<Image<Rgb24>> ComposePreviewAsync(
        IReadOnlyList<string> sourcePaths,
        Color gutterColor,
        int gutterThickness,
        ExportPreset exportPreset,
        int sourceMaxDimension,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        if (sourcePaths.Count == 0)
            throw new ArgumentException("At least one photo is required.", nameof(sourcePaths));

        var photos = await LoadSourcePhotosAsync(sourcePaths, sourceMaxDimension, cancellationToken);
        try
        {
            double targetAspect = ExportAspect(exportPreset);
            var collageOptions = new CollageOptions(gutterColor, gutterThickness, targetAspect, sourceMaxDimension);
            return await Task.Run(() => CollageComposer.Compose(photos, collageOptions).Image, cancellationToken);
        }
        finally
        {
            foreach (var photo in photos) photo.Dispose();
        }
    }

    private static async Task<Image<Rgb24>[]> LoadSourcePhotosAsync(IReadOnlyList<string> sourcePaths, int sourceMaxDimension, CancellationToken cancellationToken)
    {
        var loads = sourcePaths
            .Select(path => Task.Run(() => ImageLoader.LoadWorkingCopy(path, sourceMaxDimension), cancellationToken))
            .ToArray();
        try
        {
            return await Task.WhenAll(loads);
        }
        catch
        {
            foreach (var load in loads)
                if (load.IsCompletedSuccessfully) load.Result.Dispose();
            throw;
        }
    }

    private static double ExportAspect(ExportPreset preset) => preset switch
    {
        ExportPreset.Square            => 1080.0 / 1080.0,
        ExportPreset.InstagramPost     => 1080.0 / 1350.0,
        ExportPreset.Story             => 1080.0 / 1920.0,
        ExportPreset.TelegramLandscape => 1920.0 / 1080.0,
        _                              => 1.0
    };
}
