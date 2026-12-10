using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class PhotoAnalysisTests
{
    [Fact]
    public void DarkPhoto_IsReported_AndGetsMoreExposure()
    {
        using var image = new Image<Rgb24>(64, 64);
        image.ProcessPixelRows(rows =>
        {
            for (int y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++) row[x] = new Rgb24((byte)(10 + x), (byte)(10 + x), (byte)(10 + x));
            }
        });

        var result = PhotoAnalysis.Analyze(image);

        Assert.Contains(result.Issues, i => i.StartsWith("Dark"));
        Assert.True(result.Suggested.Exposure > 0);
        Assert.Equal("neutral", result.ColorCast);
    }

    [Theory]
    [InlineData(150, 130, 100, "warm")]
    [InlineData(100, 130, 150, "cool")]
    [InlineData(120, 140, 120, "green")]
    public void ColorCast_IsNamed(byte r, byte g, byte b, string expected)
    {
        using var image = new Image<Rgb24>(32, 32, new Rgb24(r, g, b));

        Assert.Contains(expected, PhotoAnalysis.Analyze(image).ColorCast);
    }

    [Fact]
    public void ClippedHighlights_AreReported()
    {
        using var image = new Image<Rgb24>(32, 32, new Rgb24(255, 255, 255));

        Assert.Contains(PhotoAnalysis.Analyze(image).Issues, i => i.Contains("highlights are clipped"));
    }
}
