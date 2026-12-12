using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class SharpenNoiseTests
{
    private static Image<Rgb24> Speckle()
    {
        var image = new Image<Rgb24>(128, 128);
        var random = new Random(7);
        for (int y = 0; y < 128; y++)
            for (int x = 0; x < 128; x++)
                image[x, y] = new Rgb24((byte)(120 + random.Next(-1, 2)), (byte)(120 + random.Next(-1, 2)), (byte)(120 + random.Next(-1, 2)));
        return image;
    }

    private static double Spread(Image<Rgb24> image)
    {
        double sum = 0, square = 0;
        int n = 0;
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                double v = image[x, y].G;
                sum += v; square += v * v; n++;
            }
        double mean = sum / n;
        return Math.Sqrt(square / n - mean * mean);
    }

    [Fact]
    public void Sharpness_DoesNotAmplifyFineNoise()
    {
        using var source = Speckle();
        using var sharpened = new PhotoAdjust { Sharpness = 100 }.Render(source);
        Assert.True(Spread(sharpened) <= Spread(source) * 1.05);
    }

    [Fact]
    public void Sharpness_StillSharpensARealEdge()
    {
        using var edge = new Image<Rgb24>(64, 64);
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
                edge[x, y] = x < 32 ? new Rgb24(80, 80, 80) : new Rgb24(160, 160, 160);
        using var sharpened = new PhotoAdjust { Sharpness = 80 }.Render(edge);
        Assert.True(sharpened[32, 32].G > 160 && sharpened[31, 32].G < 80);
    }

    [Fact]
    public void Sharpness_ReachesFainterDetailOnADenoisedPhoto()
    {
        using var noisy = new Image<Rgb24>(64, 64);
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
                noisy[x, y] = x % 4 < 2 ? new Rgb24(119, 119, 119) : new Rgb24(122, 122, 122);
        using var cleaned = noisy.Clone();
        PhotoAdjust.Sharpen(noisy, 1f, 64);
        PhotoAdjust.Sharpen(cleaned, 1f, 64, denoised: 1f);
        Assert.True(Spread(cleaned) > Spread(noisy));
    }

    [Fact]
    public void NoiseSliders_ExpectLittleNoiseAfterTheAiDenoiser()
    {
        using var noisy = new Image<Rgb24>(128, 128);
        var random = new Random(3);
        for (int y = 0; y < 128; y++)
            for (int x = 0; x < 128; x++)
            {
                byte v = (byte)(120 + random.Next(-20, 21));
                noisy[x, y] = new Rgb24(v, v, v);
            }
        var profile = NoiseReduction.Measure(noisy);
        Assert.Equal(profile.Luma, profile.AfterAiDenoise(0f).Luma);
        Assert.True(profile.AfterAiDenoise(1f).Luma < profile.Luma * 0.1f);
    }
}
