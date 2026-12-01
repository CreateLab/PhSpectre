using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PhSpectre.Localization;
using PhSpectre.Models;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Avalonia.Services;

public static class PaletteExportService
{
    private static readonly PhSpectre.Models.ColorPalette NoColorsPlaceholder =
        new([new PhSpectre.Models.ColorSwatch("#000000", (0, 0, 0), 1f)]);

    public static Image<Rgb24> LoadFull(string path) =>
        PhSpectre.Services.HeifContainerReader.IsHeifFile(path)
            ? PhSpectre.Services.ImageLoader.LoadWorkingCopy(path, int.MaxValue)
            : FastDecode.LoadUpright(path);

    public static async Task ExportFileAsync(
        string sourcePath, string destPath, PaletteExportSettings settings, PhSpectre.Rendering.PhotoAdjust? adjust,
        PhSpectre.ColorGrading.GradeStack? look, PhSpectre.Masking.MaskSet? masks, CancellationToken cancellationToken)
    {
        bool recipeCard = settings.Mode == ExportMode.Recipe;
        var recipe = PhSpectre.Recipes.RecipeReader.Read(sourcePath);
        if (recipeCard && recipe == null)
            throw new System.InvalidOperationException(Loc.T("No film recipe found in this photo"));
        using var developed = await Task.Run(() => PhotoPipeline.Develop(LoadFull(sourcePath), adjust, recipeCard ? null : look,
            ct: cancellationToken, masks: masks), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (recipeCard)
        {
            var qr = settings.BuildQrRenderOptions(PaletteImageRenderer.ReadMetadata(sourcePath), recipe);
            await Task.Run(() => RenderRecipeCard(developed, recipe!, destPath, settings, null, qr), cancellationToken);
        }
        else
            await ExportAsync(developed, destPath, settings, cancellationToken,
                recipe: recipe ?? PhSpectre.Recipes.RecipeReader.Read(developed));
    }

    public static async Task ExportAsync(
        Image<Rgb24> original, string destPath, PaletteExportSettings settings, CancellationToken cancellationToken,
        PaletteImageRenderer.PhotoMetadata? metadataOverride = null, FilmRecipe? recipe = null)
    {
        PhSpectre.Models.ColorPalette palette;
        if (settings.ComputeColors)
        {
            palette = await Task.Run(() => new PaletteExtractor().ExtractAsync(original, settings.Colors,
                settings.SamplingMode, cancellationToken), cancellationToken);
        }
        else
        {
            palette = NoColorsPlaceholder;
        }

        cancellationToken.ThrowIfCancellationRequested();

        var qr = settings.BuildQrRenderOptions(metadataOverride ?? PaletteImageRenderer.ReadMetadata(original), recipe);

        await Task.Run(() => PaletteImageRenderer.Render(
            original, palette, destPath,
            showHex:          settings.ShowHex,
            metaVerbosity:    settings.MetaVerbosity,
            metaStyle:        settings.MetaStyle,
            theme:            settings.Theme,
            hexBelow:         settings.HexBelow,
            showSwatches:     settings.ShowSwatches,
            downscale:        settings.HalfSize ? 2 : 1,
            format:           settings.Format,
            exportPreset:     settings.ExportPreset,
            metadataOverride: metadataOverride,
            labelScale:       settings.LabelScale,
            swatchScale:      settings.SwatchScale,
            showPercent:      settings.ShowPercent,
            swatchShape:      settings.SwatchShape,
            sortOrder:        settings.SortOrder,
            customBackground: settings.CustomBackground,
            compositionGuide: settings.CompositionGuide,
            useBlurredBackground: settings.UseBlurredBackground,
            qr:               qr), cancellationToken);
    }

    public static void RenderRecipeCard(Image<Rgb24> picture, FilmRecipe recipe, string destPath,
        PaletteExportSettings s, PaletteImageRenderer.PhotoMetadata? metadataOverride, QrRenderOptions? qr) =>
        RecipeCardRenderer.Render(picture, recipe, destPath,
            theme: s.Theme, format: s.Format, customBackground: s.CustomBackground,
            metaVerbosity: s.MetaVerbosity, metadataOverride: metadataOverride,
            labelScale: s.LabelScale, useBlurredBackground: s.UseBlurredBackground, qr: qr,
            showRecipeCard: s.ShowRecipeCard, compositionGuide: s.CompositionGuide,
            hiddenRecipeFields: s.HiddenRecipeFields, metaStyle: s.MetaStyle);

    public static Task ExportCollageAsync(
        IReadOnlyList<string> sourcePaths, string destPath, PaletteExportSettings settings,
        CancellationToken cancellationToken,
        PaletteImageRenderer.PhotoMetadata? metadataOverride = null, FilmRecipe? recipe = null)
    {
        var qrMetadata = metadataOverride ?? PaletteImageRenderer.ReadMetadata(sourcePaths[0]);
        var qr = settings.BuildQrRenderOptions(qrMetadata, recipe);

        var collageSettings = new CollageRenderSettings(
            Colors:            settings.Colors,
            SamplingMode:      settings.SamplingMode,
            ShowHex:           settings.ShowHex,
            HexBelow:          settings.HexBelow,
            MetaVerbosity:     settings.MetaVerbosity,
            MetaStyle:         settings.MetaStyle,
            Theme:             settings.Theme,
            ShowSwatches:      settings.ShowSwatches,
            Format:            settings.Format,
            ExportPreset:      settings.ExportPreset,
            LabelScale:        settings.LabelScale,
            SwatchScale:       settings.SwatchScale,
            ShowPercent:       settings.ShowPercent,
            SwatchShape:       settings.SwatchShape,
            SortOrder:         settings.SortOrder,
            CustomBackground:  settings.CustomBackground,
            CompositionGuide:  settings.CompositionGuide,
            GutterColor:       settings.GutterColor,
            GutterThickness:   settings.GutterThickness,
            SourceMaxDimension: settings.CollageSourceMaxDimension,
            ComputeColors:     settings.ComputeColors,
            Qr:                qr);

        return Task.Run(
            () => CollageService.RenderCollageAsync(sourcePaths, destPath, collageSettings, cancellationToken, metadataOverride),
            cancellationToken);
    }

    public static Task<Image<Rgb24>> ComposeCollagePreviewAsync(
        IReadOnlyList<string> sourcePaths, PaletteExportSettings settings, CancellationToken cancellationToken) =>
        CollageService.ComposePreviewAsync(sourcePaths, settings.GutterColor, settings.GutterThickness, settings.ExportPreset,
            settings.CollageSourceMaxDimension, cancellationToken);
}
