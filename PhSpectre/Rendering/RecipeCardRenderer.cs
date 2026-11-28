using PhSpectre.Models;
using PhSpectre.Recipes;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Rendering;

public static class RecipeCardRenderer
{
    private const int CardWidth = 1200;

    public static void Render(
        string sourceImagePath,
        FilmRecipe recipe,
        string outputPath,
        Theme theme = Theme.Dark,
        OutputFormat format = OutputFormat.Png,
        Color? customBackground = null,
        MetaVerbosity metaVerbosity = MetaVerbosity.Off,
        PaletteImageRenderer.PhotoMetadata? metadataOverride = null,
        float labelScale = 1f,
        bool useBlurredBackground = false,
        QrRenderOptions? qr = null,
        bool showRecipeCard = true,
        CompositionGuide compositionGuide = CompositionGuide.None,
        string? hiddenRecipeFields = null,
        MetaStyle metaStyle = MetaStyle.FilmStrip)
    {
        using var original = Image.Load<Rgb24>(sourceImagePath);
        original.Mutate(ctx => ctx.AutoOrient());
        using var canvas = BuildCanvas(original, recipe, theme, customBackground, metaVerbosity, metadataOverride,
            labelScale, useBlurredBackground, qr, showRecipeCard, compositionGuide, hiddenRecipeFields, metaStyle);
        Save(canvas, outputPath, format);
    }

    public static void Render(
        Image<Rgb24> original,
        FilmRecipe recipe,
        string outputPath,
        Theme theme = Theme.Dark,
        OutputFormat format = OutputFormat.Png,
        Color? customBackground = null,
        MetaVerbosity metaVerbosity = MetaVerbosity.Off,
        PaletteImageRenderer.PhotoMetadata? metadataOverride = null,
        float labelScale = 1f,
        bool useBlurredBackground = false,
        QrRenderOptions? qr = null,
        bool showRecipeCard = true,
        CompositionGuide compositionGuide = CompositionGuide.None,
        string? hiddenRecipeFields = null,
        MetaStyle metaStyle = MetaStyle.FilmStrip)
    {
        using var canvas = BuildCanvas(original, recipe, theme, customBackground, metaVerbosity, metadataOverride,
            labelScale, useBlurredBackground, qr, showRecipeCard, compositionGuide, hiddenRecipeFields, metaStyle);
        Save(canvas, outputPath, format);
    }

    public static Image<Rgb24> RenderToImage(
        Image<Rgb24> original,
        FilmRecipe recipe,
        Theme theme = Theme.Dark,
        Color? customBackground = null,
        MetaVerbosity metaVerbosity = MetaVerbosity.Off,
        PaletteImageRenderer.PhotoMetadata? metadataOverride = null,
        float labelScale = 1f,
        bool useBlurredBackground = false,
        QrRenderOptions? qr = null,
        bool showRecipeCard = true,
        CompositionGuide compositionGuide = CompositionGuide.None,
        string? hiddenRecipeFields = null,
        MetaStyle metaStyle = MetaStyle.FilmStrip)
        => BuildCanvas(original, recipe, theme, customBackground, metaVerbosity, metadataOverride, labelScale,
            useBlurredBackground, qr, showRecipeCard, compositionGuide, hiddenRecipeFields, metaStyle);

    private static void Save(Image<Rgb24> canvas, string outputPath, OutputFormat format)
    {
        if (format == OutputFormat.Jpeg)
            canvas.SaveAsJpeg(outputPath, new JpegEncoder { Quality = ExportDefaults.JpegQuality });
        else
            canvas.SaveAsPng(outputPath, new PngEncoder { FilterMethod = PngFilterMethod.None });
    }

    internal static List<(string Label, string Value)> BuildRows(FilmRecipe r, IReadOnlySet<string>? hidden = null) =>
        RecipeFields.BuildVisible(r, hidden).Select(f => (f.FullLabel, f.Value)).ToList();

    private static Image<Rgb24> BuildCanvas(
        Image<Rgb24> original, FilmRecipe recipe,
        Theme theme, Color? customBackground,
        MetaVerbosity metaVerbosity = MetaVerbosity.Off,
        PaletteImageRenderer.PhotoMetadata? metadataOverride = null,
        float labelScale = 1f,
        bool useBlurredBackground = false,
        QrRenderOptions? qr = null,
        bool showRecipeCard = true,
        CompositionGuide compositionGuide = CompositionGuide.None,
        string? hiddenRecipeFields = null,
        MetaStyle metaStyle = MetaStyle.FilmStrip)
    {
        var rows = showRecipeCard ? BuildRows(recipe, RecipeFields.ParseKeys(hiddenRecipeFields)) : [];

        PaletteImageRenderer.PhotoMetadata? exif = metaVerbosity == MetaVerbosity.Off
            ? null
            : (metadataOverride ?? PaletteImageRenderer.ReadMetadata(original));
        int margin = PaletteImageRenderer.CardPadding(CardWidth);

        int qrBoxSize = QrCodeRenderer.SuggestBoxSize(CardWidth);
        int qrBelowH  = QrCodeRenderer.ComputeBelowBlockHeight(qr, qrBoxSize, margin);
        int qrImgSize = qr != null ? QrCodeRenderer.PredictImageSize(qr, qrBoxSize) : 0;
        bool overlay = metaStyle == MetaStyle.Overlay;
        bool plateBesideQr = !overlay && qr != null && CardWidth - (qrImgSize + 2 * margin) >= CardWidth * 0.4;
        int plateWidth = plateBesideQr ? CardWidth - (qrImgSize + 2 * margin) : CardWidth;

        var (metaLines, metaStripH, metaFs, metaFont) = exif != null
            ? PaletteImageRenderer.PrepareStrip(exif, metaVerbosity, plateWidth)
            : ([], 0, 0f, null);
        bool plateInRow = plateBesideQr && metaLines.Length > 0;
        var text = PaletteImageRenderer.GetTextColor(theme, customBackground);
        var plateFill = theme == Theme.Light ? Color.ParseHex("EAEAEA") : Color.ParseHex("222222");
        const float platesOpacityOnBlur = 0.4f;

        int photoH = Math.Max(1, (int)Math.Round(CardWidth * (double)original.Height / original.Width));
        float photoRadius = CardWidth * 0.02f;

        string title = string.IsNullOrEmpty(recipe.FilmSimulation) ? "Custom Recipe" : recipe.FilmSimulation!;
        float titleFs = CardWidth / 22f * Math.Clamp(labelScale, 0.5f, 2f);
        var titleFont = PaletteImageRenderer.ResolveMetaFont(titleFs);
        int titleH = showRecipeCard ? (int)(titleFs * 1.8f) : 0;

        int gap = margin / 2;
        const int cols = 4;
        int plateW = (CardWidth - 2 * margin - gap * (cols - 1)) / cols;

        var valueFontProbe = PaletteImageRenderer.ResolveMetaFont(titleFs * 0.5f);
        float wrapWidth = plateW * 0.88f;
        bool anyValueWraps = rows.Any(r =>
            TextMeasurer.MeasureSize(r.Value, new TextOptions(valueFontProbe)).Width > wrapWidth);

        int plateH = (int)(titleFs * (anyValueWraps ? 3.3f : 2.4f));
        int gridRows = rows.Count == 0 ? 0 : (rows.Count + cols - 1) / cols;
        int gridH = gridRows == 0 ? 0 : gridRows * plateH + (gridRows - 1) * gap;

        int stripLayoutH = overlay ? 0 : metaStripH;
        int bottomRowH = plateInRow ? Math.Max(qrBelowH, metaStripH) : qrBelowH + stripLayoutH;
        int titleY   = photoH + margin;
        int canvasH  = photoH + margin + titleH + (gridH > 0 ? margin / 2 + gridH : 0) + margin + bottomRowH;
        int qrBlockY = plateInRow ? canvasH - bottomRowH : canvasH - stripLayoutH - qrBelowH;
        var canvas = new Image<Rgb24>(CardWidth, canvasH);
        canvas.Mutate(ctx =>
        {
            PaletteImageRenderer.FillCardBackground(ctx, original, CardWidth, canvasH, theme, customBackground, useBlurredBackground);

            using var roundedPhoto = ApplyRoundedCorners(original, CardWidth, photoH, photoRadius);
            ctx.DrawImage(roundedPhoto, new Point(0, 0), 1f);

            PaletteImageRenderer.DrawCompositionGuide(ctx, compositionGuide, 0, 0, CardWidth, photoH);

            if (showRecipeCard)
            {
                ctx.DrawText(new RichTextOptions(titleFont)
                {
                    Origin = new PointF(margin, titleY),
                    HorizontalAlignment = HorizontalAlignment.Left,
                }, title, text);

                int gridY = titleY + titleH + margin / 2;
                var labelFont = PaletteImageRenderer.ResolveMetaFont(titleFs * 0.34f);
                var valueFont = PaletteImageRenderer.ResolveMetaFont(titleFs * 0.5f);
                for (int i = 0; i < rows.Count; i++)
                {
                    int col = i % cols;
                    int row = i / cols;
                    int x = margin + col * (plateW + gap);
                    int y = gridY + row * (plateH + gap);

                    if (useBlurredBackground)
                    {
                        using var plateImg = new Image<Rgba32>(plateW, plateH);
                        plateImg.Mutate(pc => pc.Fill(plateFill, PaletteImageRenderer.RoundedRectPath(0, 0, plateW, plateH, plateH * 0.12f)));
                        ctx.DrawImage(plateImg, new Point(x, y), platesOpacityOnBlur);
                    }
                    else
                    {
                        ctx.Fill(plateFill, PaletteImageRenderer.RoundedRectPath(x, y, plateW, plateH, plateH * 0.12f));
                    }

                    var (label, value) = rows[i];
                    float cx = x + plateW / 2f;
                    float labelY = y + plateH * (anyValueWraps ? 0.2f : 0.28f);
                    float valueY = y + plateH * (anyValueWraps ? 0.62f : 0.68f);
                    ctx.DrawText(new RichTextOptions(labelFont)
                    {
                        Origin = new PointF(cx, labelY),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    }, label, text.WithAlpha(0.65f));
                    ctx.DrawText(new RichTextOptions(valueFont)
                    {
                        Origin = new PointF(cx, valueY),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        WrappingLength = wrapWidth,
                        TextAlignment = TextAlignment.Center,
                    }, value, text);
                }
            }

            if (metaStripH > 0)
            {
                int stripY = overlay ? 0 : plateInRow ? qrBlockY + (bottomRowH - metaStripH) / 2 : canvasH - metaStripH;
                PaletteImageRenderer.DrawStrip(ctx, metaLines, metaStripH, metaFs, metaFont,
                    metaStyle, theme, x: 0, y: stripY, w: plateInRow ? plateWidth : CardWidth,
                    overlayTextColor: overlay ? PaletteImageRenderer.GetOverlayTextColor(original) : null, customBackground: customBackground,
                    useBlurredBackground: useBlurredBackground);
            }

            if (qr != null)
                QrCodeRenderer.DrawBelowBlock(ctx, qr.TargetUrl, qrBoxSize, margin,
                    blockY: qrBlockY, blockWidth: CardWidth,
                    qr.Caption, qr.CaptionCamera, qr.CaptionLens,
                    theme, customBackground,
                    rowHeight: plateInRow ? bottomRowH : qrBelowH, plateInRow: plateInRow);
        });

        return canvas;
    }

    private static Image<Rgba32> ApplyRoundedCorners(Image<Rgb24> source, int w, int h, float radius)
    {
        using var resized = source.Clone(ctx => ctx.Resize(new ResizeOptions
        {
            Size    = new Size(w, h),
            Mode    = ResizeMode.Crop,
            Sampler = KnownResamplers.Box
        }));

        var rounded = new Image<Rgba32>(w, h);
        rounded.Mutate(ctx =>
        {
            var path = PaletteImageRenderer.RoundedRectPath(0, 0, w, h, radius);
            ctx.Clip(path, c => c.DrawImage(resized, Point.Empty, 1f));
        });
        return rounded;
    }
}
