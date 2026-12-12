using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class ToneShoulderTests
{
    [Fact]
    public void The_shoulder_leaves_values_alone_without_a_gain_over_one()
    {
        for (float v = 0f; v <= 1f; v += 0.05f) Assert.Equal(v, ToneMath.Shoulder(v, 1f));
        Assert.Equal(0.95f, ToneMath.Shoulder(0.95f, 0.7f));
    }

    [Theory]
    [InlineData(1.2f)]
    [InlineData(2f)]
    [InlineData(4f)]
    public void The_shoulder_is_rising_and_maps_the_top_to_white(float gain)
    {
        float last = -1f;
        for (float v = 0f; v <= gain; v += gain / 200f)
        {
            float s = ToneMath.Shoulder(v, gain);
            Assert.True(s > last);
            Assert.True(s <= 1f + 1e-5f);
            last = s;
        }
        Assert.Equal(1f, ToneMath.Shoulder(gain, gain), 4);
    }

    [Fact]
    public void Raised_exposure_keeps_steps_that_a_hard_clip_would_merge()
    {
        var row = new Rgb24[256];
        for (int i = 0; i < row.Length; i++) row[i] = new Rgb24((byte)i, (byte)i, (byte)i);
        var tone = new PhotoAdjust { Exposure = 0.5f }.ToneRows()!;
        tone(row);
        var bright = row.Skip(225).Select(p => p.R).Distinct().Count();
        Assert.True(bright >= 3, $"{bright} distinct levels for the 31 brightest inputs");
        Assert.Equal(255, row[255].R);
    }

    [Fact]
    public void A_warm_gain_does_not_clip_one_channel_flat()
    {
        var row = new Rgb24[256];
        for (int i = 0; i < row.Length; i++) row[i] = new Rgb24((byte)i, (byte)i, (byte)i);
        new PhotoAdjust { Temperature = 80, Contrast = 1 }.ToneRows()!(row);
        Assert.True(row.Skip(200).Select(p => p.R).Distinct().Count() > 30);
    }

    [Fact]
    public void A_partly_selected_colour_is_blended_not_turned_through_other_hues()
    {
        using var image = new Image<Rgb24>(1, 1);
        var start = new Rgb24(200, 120, 110);
        image[0, 0] = start;
        using var partly = new PhotoAdjust { Replace = new ColorReplace { Center = 20, Width = 20, Softness = 100, Hue = 150 } }.Render(image);
        using var fully = new PhotoAdjust { Replace = new ColorReplace { Center = 5, Width = 90, Softness = 0, Hue = 150 } }.Render(image);
        var (a, b, p) = (start, fully[0, 0], partly[0, 0]);
        Assert.NotEqual(start, p);
        Assert.InRange(p.R, Math.Min(a.R, b.R), Math.Max(a.R, b.R));
        Assert.InRange(p.G, Math.Min(a.G, b.G), Math.Max(a.G, b.G));
        Assert.InRange(p.B, Math.Min(a.B, b.B), Math.Max(a.B, b.B));
    }
}
