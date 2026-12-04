using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public sealed class ColorReplaceTests
{
    private static Image<Rgb24> Halves()
    {
        var img = new Image<Rgb24>(8, 4);
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 8; x++) img[x, y] = x < 4 ? new Rgb24(220, 40, 40) : new Rgb24(40, 60, 220);
        return img;
    }

    [Fact]
    public void Only_the_picked_hue_moves()
    {
        using var source = Halves();
        using var result = new PhotoAdjust { Replace = new ColorReplace { Center = 0, Width = 30, Hue = 120 } }.Render(source);
        Assert.True(result[0, 0].G > result[0, 0].R + 100, result[0, 0].ToString());
        Assert.Equal(source[7, 0], result[7, 0]);
    }

    [Fact]
    public void Greys_are_left_alone_and_a_neutral_replace_is_dropped()
    {
        using var grey = new Image<Rgb24>(4, 4, new Rgb24(128, 128, 128));
        using var result = new PhotoAdjust { Replace = new ColorReplace { Center = 0, Width = 90, Saturation = 100, Hue = 90 } }.Render(grey);
        Assert.Equal(grey[0, 0], result[0, 0]);
        Assert.True(new PhotoAdjust { Replace = new ColorReplace() }.Normalized().Replace == null);
        Assert.True(new PhotoAdjust { Replace = new ColorReplace { Center = 200 } }.IsNoOp);
    }

    [Fact]
    public void Saturation_and_brightness_stay_inside_the_range()
    {
        using var source = Halves();
        using var dull = new PhotoAdjust { Replace = new ColorReplace { Center = 0, Saturation = -100 } }.Render(source);
        Assert.True(Math.Abs(dull[0, 0].R - dull[0, 0].G) < 6, dull[0, 0].ToString());
        using var bright = new PhotoAdjust { Replace = new ColorReplace { Center = 240, Luminance = 100 } }.Render(source);
        Assert.True(bright[7, 0].B >= 250);
        Assert.Equal(source[0, 0], bright[0, 0]);
    }

    [Fact]
    public void The_range_wraps_around_zero()
    {
        using var source = new Image<Rgb24>(2, 2, new Rgb24(220, 40, 70));
        using var result = new PhotoAdjust { Replace = new ColorReplace { Center = 355, Width = 30, Hue = 120 } }.Render(source);
        Assert.NotEqual(source[0, 0], result[0, 0]);
    }

    [Fact]
    public void Out_of_range_values_are_clamped_and_the_text_changes_with_the_values()
    {
        var wild = new PhotoAdjust { Replace = new ColorReplace { Center = -10, Width = 500, Hue = float.NaN, Saturation = 900 } }.Normalized().Replace!;
        Assert.Equal(350f, wild.Center);
        Assert.Equal(ColorReplace.MaxWidth, wild.Width);
        Assert.Equal(0f, wild.Hue);
        Assert.Equal(100f, wild.Saturation);
        Assert.NotEqual(new PhotoAdjust { Replace = new ColorReplace { Hue = 10 } }.ToString(), new PhotoAdjust { Replace = new ColorReplace { Hue = 11 } }.ToString());
    }

    [Fact]
    public void Spectrum_puts_weight_on_the_hues_the_photo_has()
    {
        using var source = Halves();
        var spectrum = HueSpectrum.Compute(source);
        Assert.True(spectrum.Weight[0] > 0);
        Assert.True(spectrum.Weight[(int)(230f / 5)] > 0);
        Assert.Equal(0f, spectrum.Weight[(int)(120f / 5)]);

        using var grey = new Image<Rgb24>(4, 4, new Rgb24(90, 90, 90));
        var none = HueSpectrum.Compute(grey);
        Assert.True(none.IsEmpty);
        Assert.Equal(1f, none.Neutral);
    }
}
