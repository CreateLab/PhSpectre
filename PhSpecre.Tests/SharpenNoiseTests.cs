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
}
