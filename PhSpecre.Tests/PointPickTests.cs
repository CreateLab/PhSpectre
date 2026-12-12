using System.Numerics;
using PhSpectre.ColorGrading;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class PointPickTests
{
    private static Image<Rgb24> Flat(Rgb24 colour, int w = 64, int h = 48) => new(w, h, colour);

    private static Rgb24 Render(PhotoAdjust adjust, Rgb24 colour)
    {
        using var photo = Flat(colour);
        using var result = adjust.Render(photo);
        return result[10, 10];
    }

    private static int Spread(Rgb24 p) => Math.Max(p.R, Math.Max(p.G, p.B)) - Math.Min(p.R, Math.Min(p.G, p.B));

    private static (PhotoAdjust Adjust, PickOutcome Outcome) Pick(PhotoAdjust adjust, PointKind kind, Rgb24 colour)
    {
        using var photo = Flat(colour);
        return PointPick.Apply(adjust, kind, PointPick.Sample(photo, adjust, 0.5, 0.5));
    }

    [Theory]
    [InlineData(150, 130, 110)]
    [InlineData(120, 135, 155)]
    [InlineData(120, 140, 120)]
    public void GreyPoint_TurnsTheSpotGrey(byte r, byte g, byte b)
    {
        var (adjust, outcome) = Pick(new PhotoAdjust(), PointKind.Gray, new Rgb24(r, g, b));

        Assert.Equal(PickOutcome.Applied, outcome);
        Assert.InRange(Spread(Render(adjust, new Rgb24(r, g, b))), 0, 2);
    }

    [Fact]
    public void GreyPoint_FixesACastTheOldSliderRangeCouldNot()
    {
        var warm = new Rgb24(170, 140, 120);
        var (adjust, _) = Pick(new PhotoAdjust(), PointKind.Gray, warm);

        Assert.True(adjust.Temperature < -100);
        Assert.InRange(Spread(Render(adjust, warm)), 0, 2);
    }

    [Theory]
    [InlineData(252, 200, 253)]
    [InlineData(10, 8, 6)]
    public void GreyPoint_RefusesBlownOrDarkSpots(byte r, byte g, byte b)
    {
        var (adjust, outcome) = Pick(new PhotoAdjust(), PointKind.Gray, new Rgb24(r, g, b));

        Assert.False(PointPick.Changed(outcome));
        Assert.Equal(new PhotoAdjust().Temperature, adjust.Temperature);
    }

    [Theory]
    [InlineData(true, 210, 200, 180, 0, 0, 250)]
    [InlineData(true, 210, 200, 180, 90, -20, 250)]
    [InlineData(false, 22, 30, 45, 0, 0, 4)]
    [InlineData(false, 22, 30, 45, -120, 30, 4)]
    public void EndPoint_MakesTheSpotNeutral_UnderTheCurrentWhiteBalance(bool white, byte r, byte g, byte b, float temperature, float tint, int target)
    {
        var colour = new Rgb24(r, g, b);
        var start = new PhotoAdjust { Temperature = temperature, Tint = tint };

        var (adjust, outcome) = Pick(start, white ? PointKind.White : PointKind.Black, colour);
        var result = Render(adjust, colour);

        Assert.Equal(PickOutcome.Applied, outcome);
        Assert.InRange(Spread(result), 0, 2);
        Assert.InRange(result.G, target - 3, target + 3);
    }

    [Fact]
    public void BothEndPoints_HoldTheirSpots()
    {
        var dark = new Rgb24(40, 30, 28);
        var light = new Rgb24(200, 215, 225);
        var (first, _) = Pick(new PhotoAdjust(), PointKind.White, light);
        var (both, _) = Pick(first, PointKind.Black, dark);

        Assert.InRange(Render(both, light).G, 247, 253);
        Assert.InRange(Render(both, dark).G, 1, 7);
    }

    [Fact]
    public void ColouredSpot_SetsBrightnessOnly()
    {
        var yellow = new Rgb24(240, 220, 60);
        var (adjust, outcome) = Pick(new PhotoAdjust(), PointKind.White, yellow);
        var result = Render(adjust, yellow);

        Assert.Equal(PickOutcome.BrightnessOnly, outcome);
        Assert.True(Spread(result) > 100);
    }

    [Theory]
    [InlineData(true, 100, PickOutcome.NotBright)]
    [InlineData(false, 120, PickOutcome.NotDark)]
    public void EndPoint_RefusesTheWrongEnd(bool white, byte level, PickOutcome expected)
    {
        var (adjust, outcome) = Pick(new PhotoAdjust(), white ? PointKind.White : PointKind.Black, new Rgb24(level, level, level));

        Assert.Equal(expected, outcome);
        Assert.Null(adjust.Points);
    }

    [Fact]
    public void Points_SurviveTheStore_AndStayOutOfSavedLooks()
    {
        var (adjust, _) = Pick(new PhotoAdjust(), PointKind.White, new Rgb24(220, 215, 210));

        var back = System.Text.Json.JsonSerializer.Deserialize<PhotoAdjust>(System.Text.Json.JsonSerializer.Serialize(adjust))!;

        Assert.Equal(adjust.Points, back.Points);
        Assert.True(adjust.HasTone);
        Assert.Null(SavedLook.LookPart(adjust).Points);
        Assert.Null(adjust.WithoutTone().Points);
    }

    [Fact]
    public void ZoomedPart_MatchesTheWholeRender_WithPoints()
    {
        using var photo = new Image<Rgb24>(200, 150);
        for (int y = 0; y < photo.Height; y++)
        for (int x = 0; x < photo.Width; x++)
            photo[x, y] = new Rgb24((byte)x, (byte)y, (byte)(x + y));
        var adjust = new PhotoAdjust
        {
            Points = new LevelPoints(new LevelPoint(0.1f, 0.08f, 0.12f, 0.02f, 0.02f, 0.02f), new LevelPoint(0.8f, 0.82f, 0.75f, 1.02f, 0.98f, 0.9f)),
            Temperature = 40,
        };

        using var whole = adjust.Render(photo);
        using var part = PhotoPart.Render(photo, new Rectangle(30, 20, 80, 60), new PartJob(adjust));

        for (int y = 0; y < part.Height; y++)
        for (int x = 0; x < part.Width; x++)
            Assert.Equal(whole[x + 30, y + 20], part[x, y]);
    }

    [Fact]
    public void ExposureReachesFiveStops_AndTheShoulderStaysInOrder()
    {
        var adjust = new PhotoAdjust { Exposure = 9 }.Normalized();
        Assert.Equal(5f, adjust.Exposure);
        using var ramp = new Image<Rgb24>(256, 1);
        for (int x = 0; x < 256; x++) ramp[x, 0] = new Rgb24((byte)x, (byte)x, (byte)x);

        using var result = adjust.Render(ramp);

        for (int x = 1; x < 256; x++) Assert.True(result[x, 0].G >= result[x - 1, 0].G);
    }
}
