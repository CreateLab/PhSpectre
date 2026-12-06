using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Xunit;

namespace PhSpecre.Tests;

public class PhotoQualityTests
{
    private static Image<Rgb24> Checkers(int cell, byte dark = 60, byte light = 190)
    {
        var image = new Image<Rgb24>(800, 600);
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
        {
            byte v = ((x / cell) + (y / cell)) % 2 == 0 ? dark : light;
            image[x, y] = new Rgb24(v, v, v);
        }
        return image;
    }

    [Fact]
    public void Score_SharpPicture_BeatsBlurredOne()
    {
        using var sharp = Checkers(6);
        using var blurred = sharp.Clone(x => x.GaussianBlur(5f));
        Assert.True(PhotoQuality.Score(sharp).Sharpness > PhotoQuality.Score(blurred).Sharpness + 30);
        Assert.True(PhotoQuality.Score(sharp).Total > PhotoQuality.Score(blurred).Total);
    }

    [Fact]
    public void Score_BalancedExposure_BeatsBlownAndMuddy()
    {
        using var good = Checkers(6, 40, 210);
        using var blown = Checkers(6, 235, 255);
        using var dark = Checkers(6, 0, 25);
        int balanced = PhotoQuality.Score(good).Exposure;
        Assert.True(balanced > PhotoQuality.Score(blown).Exposure);
        Assert.True(balanced > PhotoQuality.Score(dark).Exposure);
    }

    [Fact]
    public void Score_HigherIso_LowersNoiseScoreAndTotal()
    {
        using var image = Checkers(6);
        var low = PhotoQuality.Score(image, 100);
        var high = PhotoQuality.Score(image, 12800);
        Assert.Equal(100, low.Noise);
        Assert.Equal(0, high.Noise);
        Assert.True(low.Total > high.Total);
    }

    [Fact]
    public void Score_WithoutIso_SkipsNoiseAndStaysInRange()
    {
        using var image = Checkers(6);
        var score = PhotoQuality.Score(image);
        Assert.Null(score.Noise);
        Assert.Null(score.Iso);
        Assert.InRange(score.Total, 0, 100);
        Assert.False(score.HasFaces);
    }
}
