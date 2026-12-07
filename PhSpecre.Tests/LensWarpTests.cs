using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class LensWarpTests
{
    public static IEnumerable<object[]> Settings()
    {
        yield return [100f, 0f, 0f];
        yield return [-100f, 0f, 0f];
        yield return [0f, 100f, 0f];
        yield return [0f, 0f, -100f];
        yield return [60f, -80f, 70f];
        yield return [-50f, 100f, -100f];
    }

    [Fact]
    public void Neutral_IsIdentity()
    {
        var warp = LensWarp.For(new PhotoAdjust(), 400, 300);
        Assert.True(warp.IsIdentity);
        Assert.Equal((0.3, 0.8), warp.ToSource(0.3, 0.8));
        Assert.False(new PhotoAdjust().HasLens);
        Assert.True(new PhotoAdjust().IsNoOp);
        Assert.False(new PhotoAdjust { KeystoneH = 5 }.IsNoOp);
    }

    [Theory]
    [MemberData(nameof(Settings))]
    public void ToCorrected_UndoesToSource(float distortion, float vertical, float horizontal)
    {
        var warp = LensWarp.For(new PhotoAdjust { Distortion = distortion, KeystoneV = vertical, KeystoneH = horizontal }, 600, 400);
        foreach (var (u, v) in new[] { (0.5, 0.5), (0.1, 0.1), (0.9, 0.2), (0.3, 0.95), (1.0, 1.0), (0.0, 0.5) })
        {
            var (su, sv) = warp.ToSource(u, v);
            var (cu, cv) = warp.ToCorrected(su, sv);
            Assert.True(Math.Abs(cu - u) < 1e-6 && Math.Abs(cv - v) < 1e-6, $"({u},{v}) came back as ({cu},{cv})");
        }
    }

    [Theory]
    [MemberData(nameof(Settings))]
    public void Frame_NeverSamplesOutsideTheSource(float distortion, float vertical, float horizontal)
    {
        var warp = LensWarp.For(new PhotoAdjust { Distortion = distortion, KeystoneV = vertical, KeystoneH = horizontal }, 600, 400);
        for (int i = 0; i <= 40; i++)
        {
            double t = i / 40.0;
            foreach (var (u, v) in new[] { (t, 0.0), (t, 1.0), (0.0, t), (1.0, t) })
            {
                var (su, sv) = warp.ToSource(u, v);
                Assert.True(su is >= -1e-6 and <= 1 + 1e-6 && sv is >= -1e-6 and <= 1 + 1e-6, $"({u},{v}) sampled ({su},{sv})");
            }
        }
    }

    [Fact]
    public void Apply_KeepsTheSizeAndTheCentre()
    {
        using var photo = new Image<Rgb24>(120, 80, new Rgb24(10, 120, 200));
        using var result = LensWarp.For(new PhotoAdjust { Distortion = 50, KeystoneV = 30 }, 120, 80).Apply(photo);
        Assert.Equal(photo.Size, result.Size);
        Assert.Equal(new Rgb24(10, 120, 200), result[60, 40]);
    }

    [Fact]
    public void Normalized_ClampsTheLensSliders()
    {
        var n = new PhotoAdjust { Distortion = 900, KeystoneV = float.NaN, KeystoneH = -900 }.Normalized();
        Assert.Equal(LensWarp.MaxDistortion, n.Distortion);
        Assert.Equal(0f, n.KeystoneV);
        Assert.Equal(-LensWarp.MaxKeystone, n.KeystoneH);
    }
}
