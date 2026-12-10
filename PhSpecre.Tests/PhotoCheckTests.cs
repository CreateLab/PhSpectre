using PhSpectre.Rendering;
using Xunit;

namespace PhSpecre.Tests;

public class PhotoCheckTests
{
    [Theory]
    [InlineData(200, 150, 125, "ok")]
    [InlineData(200, 135, 140, "pink/magenta")]
    [InlineData(190, 170, 120, "yellow/green")]
    [InlineData(150, 142, 138, "grey")]
    public void SkinTone_IsJudged(double r, double g, double b, string expected) =>
        Assert.StartsWith(expected, PhotoCheck.Judge(r, g, b).Verdict);
}
