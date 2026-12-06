using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Rendering;

public enum WatermarkCorner { BottomRight, BottomLeft, TopRight, TopLeft, Center }

public sealed record WatermarkStyle(string Text, WatermarkCorner Corner = WatermarkCorner.BottomRight, double SizePercent = 3, double OpacityPercent = 70)
{
    public bool IsOn => !string.IsNullOrWhiteSpace(Text);
}

public static class WatermarkRenderer
{
    public static void Apply(Image<Rgb24> image, WatermarkStyle? style)
    {
        if (style is not { IsOn: true }) return;
        string text = style.Text.Trim();
        float side = Math.Min(image.Width, image.Height);
        float size = Math.Max(8f, side * (float)Math.Clamp(style.SizePercent, 1, 12) / 100f);
        var font = PaletteImageRenderer.ResolveMetaFont(size);
        var bounds = TextMeasurer.MeasureBounds(text, new TextOptions(font));
        float margin = size * 0.8f;
        float w = bounds.Width, h = bounds.Height;
        float x = style.Corner switch
        {
            WatermarkCorner.BottomLeft or WatermarkCorner.TopLeft => margin,
            WatermarkCorner.Center => (image.Width - w) / 2f,
            _ => image.Width - w - margin,
        };
        float y = style.Corner switch
        {
            WatermarkCorner.TopLeft or WatermarkCorner.TopRight => margin,
            WatermarkCorner.Center => (image.Height - h) / 2f,
            _ => image.Height - h - margin,
        };
        x = Math.Max(0, x) - bounds.X;
        y = Math.Max(0, y) - bounds.Y;
        byte alpha = (byte)Math.Round(255 * Math.Clamp(style.OpacityPercent, 5, 100) / 100);
        var shadow = Color.FromRgba(0, 0, 0, (byte)(alpha / 2));
        var ink = Color.FromRgba(255, 255, 255, alpha);
        float offset = Math.Max(1f, size * 0.05f);
        image.Mutate(c =>
        {
            c.DrawText(new RichTextOptions(font) { Origin = new PointF(x + offset, y + offset) }, text, Brushes.Solid(shadow));
            c.DrawText(new RichTextOptions(font) { Origin = new PointF(x, y) }, text, Brushes.Solid(ink));
        });
    }
}
