using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class ColorGradeTests
{
    private static Image<Rgb24> Flat(byte v) => new(40, 40, new Rgb24(v, v, v));

    [Fact]
    public void A_neutral_grade_is_dropped_and_changes_nothing()
    {
        Assert.Null(ColorGrade.Normalize(new ColorGrade { ShadowHue = 200 }));
        using var img = Flat(100);
        new ColorGrade().Apply(img);
        Assert.Equal(new Rgb24(100, 100, 100), img[5, 5]);
    }

    [Fact]
    public void Shadows_take_the_shadow_tint_and_highlights_the_highlight_tint()
    {
        var grade = new ColorGrade { ShadowHue = 220, ShadowAmount = 100, HighHue = 40, HighAmount = 100 };
        using var dark = Flat(30);
        using var bright = Flat(235);
        grade.Apply(dark);
        grade.Apply(bright);
        Assert.True(dark[5, 5].B > dark[5, 5].R + 10, $"shadows are not blue: {dark[5, 5]}");
        Assert.True(bright[5, 5].R > bright[5, 5].B + 10, $"highlights are not warm: {bright[5, 5]}");
    }

    [Fact]
    public void A_midtone_tint_leaves_the_extremes_alone()
    {
        var grade = new ColorGrade { MidHue = 120, MidAmount = 100 };
        using var black = Flat(0);
        using var white = Flat(255);
        using var mid = Flat(128);
        grade.Apply(black); grade.Apply(white); grade.Apply(mid);
        Assert.Equal(new Rgb24(0, 0, 0), black[1, 1]);
        Assert.Equal(new Rgb24(255, 255, 255), white[1, 1]);
        Assert.True(mid[1, 1].G > mid[1, 1].R + 10);
    }

    [Fact]
    public void Dehaze_adds_contrast_to_a_hazy_picture_and_negative_dehaze_lifts_the_blacks()
    {
        using var hazy = new Image<Rgb24>(64, 64);
        for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) hazy[x, y] = x < 32 ? new Rgb24(150, 150, 155) : new Rgb24(200, 200, 205);
        using var clear = hazy.Clone();
        new PhotoAdjust { Dehaze = 80 }.ToneInPlace(clear, true, 64);
        Assert.True(clear[48, 32].R - clear[16, 32].R > 50, "dehaze did not widen the contrast");

        using var dark = new Image<Rgb24>(64, 64, new Rgb24(10, 10, 10));
        new PhotoAdjust { Dehaze = -80 }.ToneInPlace(dark, true, 64);
        Assert.True(dark[10, 10].R > 25, $"blacks were not lifted: {dark[10, 10]}");
    }

    [Fact]
    public void Texture_brings_out_fine_detail_and_negative_texture_smooths_it()
    {
        using var detail = new Image<Rgb24>(64, 64);
        for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) detail[x, y] = (x + y) % 2 == 0 ? new Rgb24(120, 120, 120) : new Rgb24(136, 136, 136);
        using var sharp = detail.Clone();
        using var soft = detail.Clone();
        new PhotoAdjust { Texture = 100 }.ToneInPlace(sharp, true, 64);
        new PhotoAdjust { Texture = -100 }.ToneInPlace(soft, true, 64);
        int Spread(Image<Rgb24> i) => Math.Abs(i[20, 20].R - i[21, 20].R);
        Assert.True(Spread(sharp) > Spread(detail));
        Assert.True(Spread(soft) < Spread(detail));
    }

    [Fact]
    public void The_new_sliders_count_as_edits_and_survive_json()
    {
        var a = new PhotoAdjust { Texture = 20, Grade = new ColorGrade { MidAmount = 30, MidHue = 90 } };
        Assert.True(a.HasTone && a.HasEffects && a.HasColor);
        var back = System.Text.Json.JsonSerializer.Deserialize<PhotoAdjust>(System.Text.Json.JsonSerializer.Serialize(a))!;
        Assert.Equal(a, back);
        Assert.Equal(0f, a.WithoutTone().Texture);
        Assert.Null(a.WithoutTone().Grade);
        Assert.Equal(20f, a.ToneOnly().Texture);
    }
}

public class DefringeTests
{
    [Fact]
    public void Purple_fringe_at_an_edge_is_desaturated_but_a_purple_area_is_kept()
    {
        using var img = new Image<Rgb24>(80, 40);
        for (int y = 0; y < 40; y++)
            for (int x = 0; x < 80; x++)
                img[x, y] = x < 30 ? new Rgb24(250, 250, 250) : x < 33 ? new Rgb24(150, 70, 190) : new Rgb24(20, 20, 20);
        for (int y = 0; y < 40; y++) img[70, y] = new Rgb24(150, 70, 190);
        for (int y = 0; y < 40; y++) for (int x = 60; x < 80; x++) img[x, y] = new Rgb24(150, 70, 190);

        int Spread(Rgb24 p) => Math.Max(p.R, Math.Max(p.G, p.B)) - Math.Min(p.R, Math.Min(p.G, p.B));
        int before = Spread(img[31, 20]);
        new PhotoAdjust { Defringe = 100 }.ToneInPlace(img, true, 80);
        Assert.True(Spread(img[31, 20]) < before / 2, $"fringe kept: {img[31, 20]}");
        Assert.True(Spread(img[70, 20]) > 80, $"a purple area was bleached: {img[70, 20]}");
    }

    [Fact]
    public void Defringe_counts_as_an_edit()
    {
        Assert.True(new PhotoAdjust { Defringe = 10 }.HasEffects);
        Assert.Equal(0f, new PhotoAdjust { Defringe = 10 }.WithoutTone().Defringe);
        Assert.Equal(0f, new PhotoAdjust { Defringe = -5 }.Normalized().Defringe);
    }
}
