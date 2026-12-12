using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Xunit;

namespace PhSpecre.Tests;

public class FocusStackTests
{
    private const int Width = 640;
    private const int Height = 420;

    private static Image<Rgb24> Texture()
    {
        var random = new Random(7);
        var image = new Image<Rgb24>(Width, Height);
        image.ProcessPixelRows(rows =>
        {
            for (int y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    byte v = (byte)random.Next(40, 220);
                    row[x] = new Rgb24(v, (byte)(v / 2 + 40), (byte)(255 - v));
                }
            }
        });
        image.Mutate(ctx => ctx.GaussianBlur(1.2f));
        return image;
    }

    private static Image<Rgb24> BlurHalf(Image<Rgb24> source, bool left)
    {
        var blurred = source.Clone(ctx => ctx.GaussianBlur(4f));
        var result = source.Clone();
        result.ProcessPixelRows(blurred, (target, soft) =>
        {
            for (int y = 0; y < target.Height; y++)
            {
                var row = target.GetRowSpan(y);
                var softRow = soft.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                    if ((x < row.Length / 2) == left) row[x] = softRow[x];
            }
        });
        blurred.Dispose();
        return result;
    }

    private static double Detail(Image<Rgb24> image, int x0, int x1)
    {
        double sum = 0;
        int n = 0;
        image.ProcessPixelRows(rows =>
        {
            for (int y = 1; y < rows.Height - 1; y++)
            {
                var above = rows.GetRowSpan(y - 1);
                var row = rows.GetRowSpan(y);
                var below = rows.GetRowSpan(y + 1);
                for (int x = Math.Max(x0, 1); x < Math.Min(x1, row.Length - 1); x++)
                {
                    double lap = 4 * row[x].G - row[x - 1].G - row[x + 1].G - above[x].G - below[x].G;
                    sum += Math.Abs(lap);
                    n++;
                }
            }
        });
        return sum / n;
    }

    [Fact]
    public void Stack_TwoComplementaryFrames_IsSharpEverywhere()
    {
        using var sharp = Texture();
        using var leftSoft = BlurHalf(sharp, left: true);
        using var rightSoft = BlurHalf(sharp, left: false);
        var frames = new[] { leftSoft, rightSoft };

        using var stacked = FocusStacker.Stack(2, i => frames[i].Clone(), new FocusStackOptions(Align: false), null, CancellationToken.None);

        double reference = Detail(sharp, 0, Width);
        Assert.True(Detail(stacked, 20, Width / 2 - 20) > reference * 0.8);
        Assert.True(Detail(stacked, Width / 2 + 20, Width - 20) > reference * 0.8);
        Assert.True(Detail(stacked, 20, Width / 2 - 20) > Detail(leftSoft, 20, Width / 2 - 20) * 2);
    }

    [Fact]
    public void Stack_SingleFrame_ReturnsSameSizeImage()
    {
        using var sharp = Texture();
        using var stacked = FocusStacker.Stack(1, _ => sharp.Clone(), new FocusStackOptions(), null, CancellationToken.None);

        Assert.Equal(Width, stacked.Width);
        Assert.Equal(Height, stacked.Height);
    }

    [Fact]
    public void Stack_Cancelled_Throws()
    {
        using var sharp = Texture();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            FocusStacker.Stack(2, _ => sharp.Clone(), new FocusStackOptions(), null, cts.Token));
    }

    [Theory]
    [InlineData(1.012f, 0.004f, -0.003f)]
    [InlineData(0.988f, -0.006f, 0.002f)]
    [InlineData(1.0f, 0.0f, 0.0f)]
    [InlineData(1.2f, 0.01f, -0.008f)]
    [InlineData(0.8f, -0.02f, 0.01f)]
    [InlineData(1.0f, 0.06f, 0.0f)]
    [InlineData(1.0f, -0.08f, 0.07f)]
    [InlineData(1.05f, 0.09f, -0.09f)]
    public void EstimateAlignment_RecoversScaleAndShift(float scale, float shiftX, float shiftY)
    {
        using var sharp = Texture();
        var reference = new Rgb24[Width * Height];
        sharp.CopyPixelDataTo(reference);
        var shifted = new Rgb24[reference.Length];
        FocusStacker.Warp(reference, shifted, Width, Height, new FrameAlignment(scale, shiftX, shiftY));

        var estimated = FocusStacker.EstimateAlignment(reference, shifted, Width, Height);

        Assert.InRange(estimated.Scale, 1 / scale - 0.002f, 1 / scale + 0.002f);
        Assert.InRange(Math.Abs(estimated.ShiftX) * Width, 0, Math.Abs(shiftX) * Width * 1.2f + 1.5f);
    }

    [Theory]
    [InlineData(0.02f)]
    [InlineData(-0.035f)]
    public void EstimateAlignment_RecoversATurnedFrame(float angle)
    {
        using var sharp = Texture();
        var reference = new Rgb24[Width * Height];
        sharp.CopyPixelDataTo(reference);
        var turned = new Rgb24[reference.Length];
        FocusStacker.Warp(reference, turned, Width, Height, new FrameAlignment(1.004f, 0.003f, -0.002f, angle));

        var estimated = FocusStacker.EstimateAlignment(reference, turned, Width, Height);

        Assert.InRange(estimated.Angle, -angle - 0.001f, -angle + 0.001f);
    }

    [Fact]
    public void Stack_WithBreathingFrames_AlignsBeforeMerge()
    {
        using var sharp = Texture();
        var pixels = new Rgb24[Width * Height];
        sharp.CopyPixelDataTo(pixels);
        var breathed = new Rgb24[pixels.Length];
        FocusStacker.Warp(pixels, breathed, Width, Height, new FrameAlignment(1.01f, 0.003f, 0f));
        using var second = Image.LoadPixelData<Rgb24>(breathed, Width, Height);

        using var aligned = FocusStacker.Stack(2, i => i == 0 ? sharp.Clone() : second.Clone(), new FocusStackOptions(Align: true), null, CancellationToken.None);
        using var unaligned = FocusStacker.Stack(2, i => i == 0 ? sharp.Clone() : second.Clone(), new FocusStackOptions(Align: false), null, CancellationToken.None);

        Assert.True(Detail(aligned, 40, Width - 40) > Detail(unaligned, 40, Width - 40));
    }

    [Fact]
    public void Stack_FrameWithDifferentProportions_Throws()
    {
        using var sharp = Texture();
        using var wide = new Image<Rgb24>(Width * 2, Height);
        Assert.Throws<InvalidOperationException>(() =>
            FocusStacker.Stack(2, i => i == 0 ? sharp.Clone() : wide.Clone(), new FocusStackOptions(Align: false), null, CancellationToken.None));
    }

    [Fact]
    public void Estimate_Cancelled_Throws()
    {
        using var sharp = Texture();
        var pixels = new Rgb24[Width * Height];
        sharp.CopyPixelDataTo(pixels);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => FocusStacker.EstimateAlignment(pixels, pixels, Width, Height, cts.Token));
    }
}
