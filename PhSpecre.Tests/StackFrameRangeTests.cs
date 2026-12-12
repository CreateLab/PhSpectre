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

    [Theory]
    [InlineData("C:/a/DSCF0001_stack.jpg", true)]
    [InlineData("C:/a/DSCF0001_STACK.JPG", true)]
    [InlineData("C:/a/DSCF0001.jpg", false)]
    [InlineData("C:/a/stack_01.jpg", false)]
    [InlineData("C:/a/DSCF0001_stack-2.jpg", true)]
    [InlineData("C:/a/DSCF0001_stack-x.jpg", false)]
    public void IsResultName_RecognisesPreviousResults(string path, bool expected) =>
        Assert.Equal(expected, StackFrameRange.IsResultName(path));

    [Fact]
    public void ResultPath_NeverOverwritesAnEarlierResult()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var frame = Path.Combine(folder, "DSCF0001.jpg");
            Assert.Equal(Path.Combine(folder, "DSCF0001_stack.jpg"), StackFrameRange.ResultPath(frame));
            File.WriteAllBytes(Path.Combine(folder, "DSCF0001_stack.jpg"), [1]);
            File.WriteAllBytes(Path.Combine(folder, "DSCF0001_stack-2.jpg"), [1]);
            Assert.Equal(Path.Combine(folder, "DSCF0001_stack-3.jpg"), StackFrameRange.ResultPath(frame));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void WithoutResults_DropsEarlierStacksButNeverLeavesTooFewFrames()
    {
        Assert.Equal(["a.jpg", "b.jpg"], StackFrameRange.WithoutResults(["a.jpg", "a_stack.jpg", "b.jpg", "a_stack-2.jpg"]));
        Assert.Equal(["a.jpg", "a_stack.jpg"], StackFrameRange.WithoutResults(["a.jpg", "a_stack.jpg"]));
    }

    [Fact]
    public void Auto_SingleSharpFrame_ReturnsOneFrameRange()
    {
        int?[] sharp = [5, 90, 5, 5];
        var (from, to) = StackFrameRange.Auto(sharp, 1, 4, 0.9, 0);
        Assert.Equal(from, to);
    }
}
