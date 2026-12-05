using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class HorizonDetectorTests
{
    private static Image<Rgb24> Scene(float tilt)
    {
        var image = new Image<Rgb24>(900, 600);
        double t = tilt * Math.PI / 180, cos = Math.Cos(t), sin = Math.Sin(t);
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
        {
            double r = 0, g = 0, b = 0;
            for (int sy = 0; sy < 4; sy++)
            for (int sx = 0; sx < 4; sx++)
            {
                double px = x - 450 + (sx + 0.5) / 4, py = y - 300 + (sy + 0.5) / 4;
                double u = px * cos + py * sin, v = -px * sin + py * cos;
                bool post = ((u % 150) + 150) % 150 > 140 && v > -180 && v < 0;
                var c = post ? new Rgb24(30, 30, 30) : v < 0 ? new Rgb24(190, 205, 230) : new Rgb24(70, 90, 60);
                r += c.R; g += c.G; b += c.B;
            }
            image[x, y] = new Rgb24((byte)(r / 16), (byte)(g / 16), (byte)(b / 16));
        }
        return image;
    }

    [Theory]
    [InlineData(-9f)]
    [InlineData(-3f)]
    [InlineData(1.5f)]
    [InlineData(6f)]
    [InlineData(12f)]
    public void FindsTheTurnThatLevelsTheScene(float tilt)
    {
        using var image = Scene(tilt);
        var found = HorizonDetector.Detect(image, PhotoAdjust.MaxStraighten);
        Assert.NotNull(found);
        Assert.InRange(found.Value, -tilt - 0.4f, -tilt + 0.4f);
    }

    [Theory]
    [InlineData(-7f)]
    [InlineData(4f)]
    public void AppliedStraightenLeavesNothingToCorrect(float tilt)
    {
        using var image = Scene(tilt);
        var found = HorizonDetector.Detect(image, PhotoAdjust.MaxStraighten)!.Value;
        using var levelled = new PhotoAdjust { Straighten = found }.Render(image);
        var again = HorizonDetector.Detect(levelled, PhotoAdjust.MaxStraighten);
        Assert.NotNull(again);
        Assert.InRange(again.Value, -0.4f, 0.4f);
    }

    [Fact]
    public void LevelSceneStaysLevel()
    {
        using var image = Scene(0f);
        Assert.Equal(0f, HorizonDetector.Detect(image, PhotoAdjust.MaxStraighten));
    }

    [Fact]
    public void RefusesTiltBeyondTheLimit()
    {
        using var image = Scene(25f);
        Assert.Null(HorizonDetector.Detect(image, PhotoAdjust.MaxStraighten));
    }

    [Fact]
    public void RefusesNoiseAndFlatPictures()
    {
        var random = new Random(3);
        using var noise = new Image<Rgb24>(640, 427);
        for (int y = 0; y < noise.Height; y++)
        for (int x = 0; x < noise.Width; x++)
            noise[x, y] = new Rgb24((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
        using var flat = new Image<Rgb24>(300, 200, new Rgb24(120, 120, 120));
        Assert.Null(HorizonDetector.Detect(noise, PhotoAdjust.MaxStraighten));
        Assert.Null(HorizonDetector.Detect(flat, PhotoAdjust.MaxStraighten));
    }
}
