using Xunit;
using PhSpectre.Raw;

namespace PhSpecre.Tests;

public class RawMemoryBudgetTests
{
    private const long Gb = 1L << 30;

    [Fact]
    public void FullFrameOf40MpNeedsAboutAGigabyte()
    {
        var estimate = RawMemoryBudget.Estimate(7752, 5178, half: false);

        Assert.InRange(estimate, Gb * 7 / 10, Gb);
    }

    [Fact]
    public void HalfSizeNeedsAFractionOfFullFrame()
    {
        var full = RawMemoryBudget.Estimate(7752, 5178, half: false);
        var half = RawMemoryBudget.Estimate(7752, 5178, half: true);

        Assert.True(half * 2 < full);
    }

    [Fact]
    public void FullFrameIsRefusedWhenPhoneHasLittleFreeMemory()
    {
        Assert.False(RawMemoryBudget.Fits(7752, 5178, half: false, fileBytes: 80L << 20, availableMemory: 1L * Gb));
        Assert.True(RawMemoryBudget.Fits(7752, 5178, half: false, fileBytes: 80L << 20, availableMemory: 4L * Gb));
    }

    [Fact]
    public void HalfSizeFitsWhereFullFrameDoesNot()
    {
        Assert.True(RawMemoryBudget.Fits(7752, 5178, half: true, fileBytes: 80L << 20, availableMemory: 1L * Gb));
    }
}
