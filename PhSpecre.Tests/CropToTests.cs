using PhSpectre.Rendering;
using Xunit;

namespace PhSpecre.Tests;

public class CropToTests
{
    [Theory]
    [InlineData(0.1, 0.1, 0.7, 0.7)]
    [InlineData(0.4, 0.0, 1.0, 1.0)]
    [InlineData(0.0, 0.2, 0.75, 0.9)]
    public void KeptArea_ContainsTheAskedRectangle(double left, double top, double right, double bottom)
    {
        var kept = new PhotoAdjust().Keeping(1200, 800, left, top, right, bottom).KeptArea(1200, 800);

        Assert.True(kept.Left <= left + 0.01 && kept.Top <= top + 0.01, kept.ToString());
        Assert.True(kept.Right >= right - 0.01 && kept.Bottom >= bottom - 0.01, kept.ToString());
    }

    [Fact]
    public void TiltedFrameAtFullHeight_StillMovesSideways()
    {
        var kept = new PhotoAdjust { Straighten = -2.5f }.Keeping(7728, 5152, 0.135, 0, 0.69, 1, "4:5").KeptArea(7728, 5152);

        Assert.InRange(kept.Left, 0.13, 0.15);
    }

    [Fact]
    public void GivenRatio_IsUsed()
    {
        var cropped = new PhotoAdjust().Keeping(1200, 800, 0.25, 0.1, 0.65, 0.9, "4:5");

        Assert.Equal(0.8, cropped.Aspect);
    }
}
