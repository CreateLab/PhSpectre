using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class AutoColorTests
{
    private static Image<Rgb24> Stripes(params Rgb24[] colours)
    {
        var photo = new Image<Rgb24>(colours.Length * 40, 80);
        for (int y = 0; y < photo.Height; y++)
        for (int x = 0; x < photo.Width; x++)
            photo[x, y] = colours[x / 40];
        return photo;
    }

    private static SkinMask Skin(float left, float right)
    {
        var values = new float[100];
        for (int i = 0; i < 100; i++) values[i] = i % 10 >= left * 10 && i % 10 < right * 10 ? 1f : 0f;
        return new SkinMask(values, 10, 10);
    }

    [Fact]
    public void CastOverGreys_IsMostlyTakenOut()
    {
        using var photo = Stripes(new(70, 62, 52), new(140, 125, 105), new(200, 182, 156), new(110, 98, 82));

        var found = AutoColor.Suggest(photo, new PhotoAdjust(), null);
        using var result = new PhotoAdjust { Temperature = found.Temperature, Tint = found.Tint }.Render(photo);

        Assert.False(found.FromSkin);
        Assert.True(found.Temperature < -30);
        var p = result[90, 10];
        Assert.InRange(p.R - p.B, -5, 15);
    }

    [Fact]
    public void GreenScene_IsNotPushedToMagenta()
    {
        using var photo = Stripes(new(40, 90, 30), new(60, 120, 40), new(90, 150, 60), new(30, 70, 20));

        var found = AutoColor.Suggest(photo, new PhotoAdjust(), null);

        Assert.InRange(found.Tint, -5, 5);
        Assert.InRange(found.Temperature, -60, 60);
    }

    [Fact]
    public void MonochromePhoto_IsLeftAlone()
    {
        using var photo = Stripes(new(60, 60, 60), new(180, 180, 180));

        var found = AutoColor.Suggest(photo, new PhotoAdjust(), null);

        Assert.Equal(new AutoColorResult(0, 0, 0, false), found);
    }

    [Fact]
    public void PinkSkin_IsNudgedTowardsItsRange_WithoutRunningAway()
    {
        var skin = new Rgb24(200, 140, 142);
        using var photo = Stripes(skin, skin, new(128, 128, 128), new(90, 90, 90));

        var frame = AutoColor.Suggest(photo, new PhotoAdjust(), null);
        var people = AutoColor.Suggest(photo, new PhotoAdjust(), Skin(0f, 0.5f));

        Assert.True(people.FromSkin);
        Assert.InRange(Math.Abs(people.Temperature - frame.Temperature), 0f, 31f);
        Assert.InRange(Math.Abs(people.Tint - frame.Tint), 0f, 41f);
        Assert.True(Hue(photo, people) > Hue(photo, frame) + 3f);
    }

    private static float Hue(Image<Rgb24> photo, AutoColorResult found)
    {
        using var result = new PhotoAdjust { Temperature = found.Temperature, Tint = found.Tint }.Render(photo);
        var p = result[10, 10];
        return AutoColor.Hue(new System.Numerics.Vector3(
            ToneMath.SrgbToLinear(p.R / 255f), ToneMath.SrgbToLinear(p.G / 255f), ToneMath.SrgbToLinear(p.B / 255f)));
    }

    [Fact]
    public void LittleSkin_DoesNotSteerTheResult()
    {
        using var photo = Stripes(new(205, 140, 160), new(128, 128, 128), new(90, 90, 90), new(160, 160, 160), new(70, 70, 70),
            new(128, 128, 128), new(90, 90, 90), new(160, 160, 160), new(70, 70, 70), new(100, 100, 100));
        var tiny = new float[1000];
        for (int y = 0; y < 10; y++)
        for (int x = 0; x < 2; x++) tiny[y * 100 + x] = 1f;

        var found = AutoColor.Suggest(photo, new PhotoAdjust(), new SkinMask(tiny, 100, 10));

        Assert.False(found.FromSkin);
    }
}
