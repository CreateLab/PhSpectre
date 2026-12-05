using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Xunit;

namespace PhSpecre.Tests;

public class PhotoAdjustTests
{
    private static Image<Rgb24> Photo(int w, int h, Rgb24 c) => new(w, h, c);

    [Fact]
    public void Default_IsNoOp_AndKeepsPixels()
    {
        var a = new PhotoAdjust();
        Assert.True(a.IsNoOp);
        using var src = Photo(40, 30, new Rgb24(10, 20, 30));
        using var o = a.Render(src);
        Assert.Equal((40, 30), (o.Width, o.Height));
        Assert.Equal(new Rgb24(10, 20, 30), o[5, 5]);
    }

    [Fact]
    public void Quarter_SwapsDimensions()
    {
        var a = new PhotoAdjust { Quarter = 1 };
        using var src = Photo(40, 30, new Rgb24(1, 2, 3));
        using var o = a.Render(src);
        Assert.Equal((30, 40), (o.Width, o.Height));
        Assert.Equal((30, 40), a.OutputSize(40, 30));
    }

    [Fact]
    public void Quarter_WrapsAndNegativeIsClamped()
    {
        Assert.Equal(3, new PhotoAdjust { Quarter = -1 }.Normalized().Quarter);
        Assert.Equal(1, new PhotoAdjust { Quarter = 5 }.Normalized().Quarter);
    }

    [Theory]
    [InlineData(300, 200, 1.0)]
    [InlineData(200, 300, 4.0 / 5)]
    [InlineData(300, 200, 16.0 / 9)]
    public void Aspect_CropsToRatio_NeverGrows(int pw, int ph, double ratio)
    {
        var a = new PhotoAdjust { Aspect = ratio };
        using var src = Photo(pw, ph, new Rgb24(9, 9, 9));
        using var o = a.Render(src);
        Assert.InRange((double)o.Width / o.Height, ratio - 0.02, ratio + 0.02);
        Assert.True(o.Width <= pw && o.Height <= ph);
        Assert.True(o.Width == pw || o.Height == ph);
    }

    [Fact]
    public void Straighten_LeavesNoEmptyCorners()
    {
        var a = new PhotoAdjust { Straighten = 10 };
        using var src = Photo(300, 200, new Rgb24(200, 100, 50));
        using var o = a.Render(src);
        Assert.True(o.Width < 300 && o.Height < 200);
        Assert.InRange((double)o.Width / o.Height, 1.49, 1.51);
        foreach (var (x, y) in new[] { (0, 0), (o.Width - 1, 0), (0, o.Height - 1), (o.Width - 1, o.Height - 1) })
        {
            var p = o[x, y];
            Assert.True(p.R > 150 && p.G > 70, $"corner {x},{y} is {p}");
        }
    }

    [Fact]
    public void Pan_MovesCrop_AndIsClampedInsideThePhoto()
    {
        using var src = new Image<Rgb24>(400, 200);
        for (int y = 0; y < 200; y++) for (int x = 0; x < 400; x++) src[x, y] = new Rgb24((byte)(x / 2), 0, 0);
        using var centre = new PhotoAdjust { Zoom = 2 }.Render(src);
        using var right = new PhotoAdjust { Zoom = 2, PanX = 0.4f }.Render(src);
        Assert.True(right[0, 0].R > centre[0, 0].R);
        using var far = new PhotoAdjust { Zoom = 2, PanX = 4f }.Render(src);
        Assert.Equal((200, 100), (far.Width, far.Height));
        Assert.InRange(far[0, 0].R, 98, 100);
    }

    [Theory]
    [InlineData(10f, 2f, 3f, 3f)]
    [InlineData(-8f, 1.5f, -3f, 2f)]
    [InlineData(12f, 1f, 4f, -4f)]
    public void Pan_WithStraighten_NeverShowsEmptyCorners(float angle, float zoom, float px, float py)
    {
        var a = new PhotoAdjust { Straighten = angle, Zoom = zoom, PanX = px, PanY = py };
        using var src = Photo(300, 200, new Rgb24(200, 100, 50));
        using var o = a.Render(src);
        foreach (var (x, y) in new[] { (0, 0), (o.Width - 1, 0), (0, o.Height - 1), (o.Width - 1, o.Height - 1) })
        {
            var p = o[x, y];
            Assert.True(p.R > 150 && p.G > 70, $"corner {x},{y} is {p}");
        }
    }

    [Theory]
    [InlineData(7f, 2f, 0.3f, -0.2f)]
    [InlineData(-12f, 3f, -0.5f, 0.4f)]
    public void Straighten_RegionRotate_MatchesFullRotate(float angle, float zoom, float px, float py)
    {
        using var src = new Image<Rgb24>(600, 400);
        for (int y = 0; y < 400; y++) for (int x = 0; x < 600; x++) src[x, y] = new Rgb24((byte)(x / 3), (byte)(y / 2), (byte)((x + y) / 5));
        var a = new PhotoAdjust { Straighten = angle, Zoom = zoom, PanX = px, PanY = py };
        using var fast = a.Render(src);
        var (cw, ch) = a.OutputSize(600, 400);
        var (pxc, pyc) = a.ClampedPan(600, 400);
        using var full = src.Clone(x => x.Rotate(angle));
        int rx = (int)Math.Round((full.Width - cw) / 2.0 + pxc * cw), ry = (int)Math.Round((full.Height - ch) / 2.0 + pyc * ch);
        using var refImg = full.Clone(x => x.Crop(new Rectangle(rx, ry, cw, ch)));
        Assert.Equal((cw, ch), (fast.Width, fast.Height));
        long diff = 0;
        for (int y = 0; y < ch; y += 5) for (int x = 0; x < cw; x += 5) diff += Math.Abs(fast[x, y].R - refImg[x, y].R) + Math.Abs(fast[x, y].G - refImg[x, y].G);
        Assert.True(diff / (double)((cw / 5 + 1) * (ch / 5 + 1)) < 4, $"mean diff {diff}");
    }

    [Fact]
    public void ClampedPan_ZeroWhenThereIsNoSlack()
    {
        var (x, y) = new PhotoAdjust { PanX = 2, PanY = 2 }.ClampedPan(300, 200);
        Assert.Equal((0f, 0f), (x, y));
    }

    [Fact]
    public void ClampedPan_ImpossibleAxisDoesNotMoveTheOther()
    {
        var wide = new PhotoAdjust { Aspect = 0.8, PanX = 0.2f, PanY = -0.3f }.ClampedPan(600, 400);
        var alone = new PhotoAdjust { Aspect = 0.8, PanX = 0.2f }.ClampedPan(600, 400);
        Assert.Equal(alone.X, wide.X);
        Assert.True(wide.X > 0f);
        Assert.Equal(0f, wide.Y);
    }

    [Fact]
    public void ClampedPan_NeverReturnsNegativeZero()
    {
        var (x, y) = new PhotoAdjust { Aspect = 0.8, PanX = -0.4f, PanY = -0.5f }.ClampedPan(600, 400);
        Assert.False(float.IsNegative(y));
        Assert.True(x < 0f);
    }

    [Fact]
    public void Clarity_StrengthensMidtoneEdges_SoftensWhenNegative_KeepsFlatAreas()
    {
        using var src = new Image<Rgb24>(120, 40);
        for (int y = 0; y < 40; y++) for (int x = 0; x < 120; x++) src[x, y] = x < 60 ? new Rgb24(110, 110, 110) : new Rgb24(150, 150, 150);
        using var up = new PhotoAdjust { Clarity = 80 }.Render(src);
        using var down = new PhotoAdjust { Clarity = -80 }.Render(src);
        Assert.Equal(new Rgb24(110, 110, 110), up[2, 20]);
        Assert.True(up[58, 20].R < 110 && up[61, 20].R > 150);
        Assert.True(down[58, 20].R > 110 && down[61, 20].R < 150);
    }

    [Fact]
    public void Zoom_ShrinksCrop()
    {
        using var src = Photo(400, 200, new Rgb24(1, 1, 1));
        using var o = new PhotoAdjust { Zoom = 2 }.Render(src);
        Assert.Equal((200, 100), (o.Width, o.Height));
    }

    [Fact]
    public void Exposure_PlusOneStop_Brightens_MinusDarkens_ZeroKeeps()
    {
        using var src = Photo(4, 4, new Rgb24(100, 100, 100));
        using var up = new PhotoAdjust { Exposure = 1 }.Render(src);
        using var down = new PhotoAdjust { Exposure = -1 }.Render(src);
        Assert.True(up[0, 0].R > 100 && down[0, 0].R < 100);
        using var same = new PhotoAdjust { Exposure = 0 }.Render(src);
        Assert.Equal(new Rgb24(100, 100, 100), same[0, 0]);
    }

    [Fact]
    public void Exposure_ClipsWhiteAndKeepsBlack()
    {
        using var src = Photo(2, 1, new Rgb24(250, 0, 0));
        using var o = new PhotoAdjust { Exposure = 3 }.Render(src);
        Assert.Equal(new Rgb24(255, 0, 0), o[0, 0]);
    }

    [Fact]
    public void OutOfRange_IsClamped_NotRejected()
    {
        var n = new PhotoAdjust { Straighten = 90, Zoom = 50, Exposure = float.NaN, Aspect = 99 }.Normalized();
        Assert.Equal(PhotoAdjust.MaxStraighten, n.Straighten);
        Assert.Equal(PhotoAdjust.MaxZoom, n.Zoom);
        Assert.Equal(0f, n.Exposure);
        Assert.Equal(PhotoFrame.MaxAspect, n.Aspect);
    }

    [Fact]
    public void Render_DoesNotTouchSource()
    {
        using var src = Photo(50, 50, new Rgb24(80, 80, 80));
        using var _ = new PhotoAdjust { Quarter = 1, Straighten = 5, Aspect = 1.0, Exposure = 1 }.Render(src);
        Assert.Equal((50, 50), (src.Width, src.Height));
        Assert.Equal(new Rgb24(80, 80, 80), src[0, 0]);
    }

    private static Rgb24 Mid(PhotoAdjust a, Rgb24 c) { using var src = Photo(8, 8, c); using var o = a.Render(src); return o[4, 4]; }

    [Fact]
    public void Contrast_SpreadsAroundMiddle()
    {
        Assert.True(Mid(new PhotoAdjust { Contrast = 80 }, new Rgb24(200, 200, 200)).R > 200);
        Assert.True(Mid(new PhotoAdjust { Contrast = 80 }, new Rgb24(60, 60, 60)).R < 60);
    }

    [Fact]
    public void Highlights_AndShadows_MoveTheirRange()
    {
        Assert.True(Mid(new PhotoAdjust { Highlights = -80 }, new Rgb24(230, 230, 230)).R < 230);
        Assert.True(Mid(new PhotoAdjust { Shadows = 80 }, new Rgb24(30, 30, 30)).R > 30);
        Assert.InRange(Mid(new PhotoAdjust { Highlights = -80 }, new Rgb24(128, 128, 128)).R, 118, 128);
    }

    [Fact]
    public void Saturation_ZeroGivesGray_AndPlusStrengthens()
    {
        var gray = Mid(new PhotoAdjust { Saturation = -100 }, new Rgb24(200, 100, 50));
        Assert.InRange(Math.Abs(gray.R - gray.B), 0, 2);
        var vivid = Mid(new PhotoAdjust { Saturation = 60 }, new Rgb24(200, 100, 50));
        Assert.True(vivid.R - vivid.B > 150);
    }

    [Fact]
    public void Temperature_WarmAddsRed_CoolAddsBlue()
    {
        var warm = Mid(new PhotoAdjust { Temperature = 60 }, new Rgb24(128, 128, 128));
        var cool = Mid(new PhotoAdjust { Temperature = -60 }, new Rgb24(128, 128, 128));
        Assert.True(warm.R > warm.B);
        Assert.True(cool.B > cool.R);
    }

    [Fact]
    public void Vignette_DarkensCorners_NotCentre()
    {
        using var src = Photo(100, 100, new Rgb24(200, 200, 200));
        using var o = new PhotoAdjust { Vignette = -80 }.Render(src);
        Assert.True(o[0, 0].R < 150);
        Assert.Equal(200, o[50, 50].R);
    }

    [Fact]
    public void Grain_IsDeterministic_AndSharpen_KeepsFlatAreas()
    {
        using var src = Photo(40, 40, new Rgb24(120, 120, 120));
        using var a = new PhotoAdjust { Grain = 50 }.Render(src);
        using var b = new PhotoAdjust { Grain = 50 }.Render(src);
        Assert.Equal(a[7, 9], b[7, 9]);
        using var s = new PhotoAdjust { Sharpness = 80 }.Render(src);
        Assert.Equal(new Rgb24(120, 120, 120), s[20, 20]);
    }

    [Fact]
    public void Tone_Zero_IsNoOp_AndOutOfRangeIsClamped()
    {
        Assert.True(new PhotoAdjust().IsNoOp);
        Assert.False(new PhotoAdjust { Contrast = 1 }.IsNoOp);
        var n = new PhotoAdjust { Contrast = 900, Grain = -5, Tint = float.NaN }.Normalized();
        Assert.Equal((100f, 0f, 0f), (n.Contrast, n.Grain, n.Tint));
    }

    [Fact]
    public void Tone_WorksAfterStraighten()
    {
        using var src = Photo(300, 200, new Rgb24(100, 100, 100));
        using var o = new PhotoAdjust { Straighten = 5, Zoom = 2, Temperature = 50 }.Render(src);
        Assert.True(o[10, 10].R > o[10, 10].B);
    }

    private static Image<Rgb24> Lamp(int size, Rgb24 colour)
    {
        var img = Photo(size, size, new Rgb24(10, 10, 10));
        for (int y = size * 2 / 5; y < size * 3 / 5; y++)
            for (int x = size * 2 / 5; x < size * 3 / 5; x++) img[x, y] = colour;
        return img;
    }

    [Fact]
    public void Glow_SpreadsTheColourOfALight_AndLeavesFarCornersAlone()
    {
        using var src = Lamp(200, new Rgb24(255, 20, 200));
        using var o = new PhotoAdjust { Glow = 100 }.Render(src);
        var beside = o[74, 100];
        Assert.True(beside.R > 30, $"no glow beside the light: {beside}");
        Assert.True(beside.R > beside.G && beside.B > beside.G);
        Assert.InRange(o[0, 0].R, 10, 14);
        Assert.True(new PhotoAdjust { Glow = 1 }.HasEffects);
        Assert.True(new PhotoAdjust { Glow = 1 }.WithoutTone().IsNoOp);
        Assert.Equal(1f, new PhotoAdjust { Glow = 1 }.ToneOnly().Glow);
    }

    [Fact]
    public void Halation_PutsAWarmFringeAroundWhiteLight()
    {
        using var src = Lamp(200, new Rgb24(255, 255, 255));
        using var o = new PhotoAdjust { Halation = 100 }.Render(src);
        var beside = o[78, 100];
        Assert.True(beside.R > beside.G + 15 && beside.G >= beside.B, $"fringe is not warm: {beside}");
        Assert.Equal(new Rgb24(255, 255, 255), o[100, 100]);
    }

    [Fact]
    public void GlowAndHalation_LeaveADarkPictureUntouched()
    {
        using var src = Photo(120, 80, new Rgb24(90, 60, 40));
        using var o = new PhotoAdjust { Glow = 100, Halation = 100 }.Render(src);
        Assert.Equal(new Rgb24(90, 60, 40), o[60, 40]);
    }

    [Fact]
    public void Glow_LooksTheSameOnPreviewAndFullSize()
    {
        using var small = Lamp(600, new Rgb24(40, 255, 120));
        using var large = Lamp(2400, new Rgb24(40, 255, 120));
        var adjust = new PhotoAdjust { Glow = 80, Halation = 40 };
        using var a = adjust.Render(small);
        using var b = adjust.Render(large);
        foreach (var x in new[] { 150, 200, 225 })
            Assert.InRange(b[x * 4, 1200].G, a[x, 300].G - 6, a[x, 300].G + 6);
    }
}
