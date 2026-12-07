using PhSpectre.Rendering;
using Xunit;

namespace PhSpecre.Tests;

public class StackFrameRangeTests
{
    [Fact]
    public void DefaultsToEveryFrame() =>
        Assert.Equal([0, 1, 2, 3], StackFrameRange.Pick(4, null, null));

    [Fact]
    public void RangeIsOneBasedAndInclusive() =>
        Assert.Equal([5, 6, 7], StackFrameRange.Pick(10, 6, 8));

    [Fact]
    public void Auto_KeepsTheRunAroundThePeak_AndDropsBlurredEnds()
    {
        int?[] sharp = [10, 40, 70, 80, 75, 30, 72, 20];
        Assert.Equal((3, 5), StackFrameRange.Auto(sharp, 1, 8, 0.6, 0));
    }

    [Fact]
    public void Auto_StaysInsideTheGivenRange()
    {
        int?[] sharp = [90, 80, 40, 70, 60, 20];
        Assert.Equal((4, 5), StackFrameRange.Auto(sharp, 3, 6, 0.6, 0));
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(2, 11)]
    [InlineData(5, 3)]
    [InlineData(4, 4)]
    public void RejectsBadRanges(int from, int to) =>
        Assert.Throws<InvalidOperationException>(() => StackFrameRange.Pick(10, from, to));
}
