using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class HealTests
{
    private static Image<Rgb24> Dusty()
    {
        var img = new Image<Rgb24>(600, 400);
        for (int y = 0; y < 400; y++)
            for (int x = 0; x < 600; x++)
            {
                int v = 120 + (int)(30 * Math.Sin(x / 17.0) * Math.Cos(y / 23.0)) + x / 20;
                img[x, y] = new Rgb24((byte)v, (byte)(v + 5), (byte)(v - 5));
            }
        for (int y = 190; y <= 210; y++)
            for (int x = 290; x <= 310; x++)
                if ((x - 300) * (x - 300) + (y - 200) * (y - 200) <= 49) img[x, y] = new Rgb24(10, 10, 10);
        return img;
    }

    private static HealSet Spot(bool copy = false) => new([new HealSpot(0.5f, 0.5f, 0.02f, 0.06f, 0.0f, copy)]);

    [Fact]
    public void A_dark_speck_is_filled_from_its_surroundings()
    {
        using var photo = Dusty();
        using var healed = new PhotoAdjust { Spots = Spot() }.Render(photo);
        var around = photo[300, 170];
        var now = healed[300, 200];
        Assert.True(now.R > 60 && Math.Abs(now.R - around.R) < 45, $"speck still there: {now}, around {around}");
        Assert.Equal(photo[50, 50], healed[50, 50]);
        Assert.Equal(photo[500, 350], healed[500, 350]);
    }

    [Fact]
    public void A_patch_from_a_differently_lit_place_takes_on_the_shading_around_the_spot()
    {
        using var photo = new Image<Rgb24>(600, 400);
        for (int y = 0; y < 400; y++)
            for (int x = 0; x < 600; x++)
            {
                int v = (int)(60 + 0.004 * (x - 300) * (x - 300) + 0.3 * y);
                photo[x, y] = new Rgb24((byte)v, (byte)v, (byte)v);
            }
        using var clean = photo.Clone();
        for (int y = 193; y <= 207; y++)
            for (int x = 293; x <= 307; x++)
                if ((x - 300) * (x - 300) + (y - 200) * (y - 200) <= 49) photo[x, y] = new Rgb24(5, 5, 5);
        var spot = new HealSet([new HealSpot(0.5f, 0.5f, 14f / 600, 70f / 600, 0)]);
        using var healed = new PhotoAdjust { Spots = spot }.Render(photo);
        int worst = 0;
        for (int y = 190; y <= 210; y++)
            for (int x = 290; x <= 310; x++) worst = Math.Max(worst, Math.Abs(healed[x, y].R - clean[x, y].R));
        Assert.True(worst <= 3, $"worst {worst}");
    }

    [Fact]
    public void A_tile_of_the_zoomed_view_matches_the_whole_render()
    {
        using var photo = Dusty();
        var adjust = new PhotoAdjust { Spots = Spot(), Contrast = 10 };
        using var whole = adjust.Render(photo);
        foreach (var at in new[] { new Rectangle(250, 150, 100, 100), new Rectangle(300, 190, 120, 40), new Rectangle(0, 0, 200, 160) })
        {
            using var part = PhotoPart.Render(photo, at, new PartJob(adjust));
            long diff = 0;
            for (int y = 0; y < at.Height; y++)
                for (int x = 0; x < at.Width; x++)
                    diff += Math.Abs(part[x, y].G - whole[at.X + x, at.Y + y].G);
            Assert.True(diff / (double)(at.Width * at.Height) < 0.2, $"{at}: mean difference {diff / (double)(at.Width * at.Height):0.00}");
        }
    }

    [Fact]
    public void A_rotated_photo_keeps_the_spot_where_the_dust_was()
    {
        using var photo = Dusty();
        var adjust = new PhotoAdjust { Spots = Spot(), Quarter = 1 };
        using var whole = adjust.Render(photo);
        Assert.Equal((400, 600), (whole.Width, whole.Height));
        var (x, y) = (400 - 1 - 200, 300);
        Assert.True(whole[x, y].R > 60, $"rotated speck still there: {whole[x, y]}");
    }

    [Fact]
    public void The_finder_picks_a_patch_that_is_not_the_speck()
    {
        using var photo = Dusty();
        var (dx, dy) = HealSet.FindDonor(photo, 300, 200, 12);
        Assert.True(Math.Sqrt(dx * dx + dy * dy) >= 12 * 2.5, $"donor too close: {dx},{dy}");
        var donor = photo[(int)(300 + dx), (int)(200 + dy)];
        Assert.True(donor.R > 60, $"donor is dark: {donor}");
    }

    [Fact]
    public void Spots_compare_by_value_survive_json_and_clean_up()
    {
        Assert.Equal(Spot(), Spot());
        var a = new PhotoAdjust { Spots = Spot() };
        var back = System.Text.Json.JsonSerializer.Deserialize<PhotoAdjust>(System.Text.Json.JsonSerializer.Serialize(a))!;
        Assert.Equal(a, back);
        Assert.False(a.IsNoOp);
        Assert.Null(a.WithoutCleaning().Spots);
        Assert.NotNull(a.CleaningOnly().Spots);
        Assert.Null(HealSet.Normalize(new HealSet([new HealSpot(float.NaN, 0, 0.01f, 0, 0)])));
        Assert.True(a.WithoutTone().WithoutCleaning().IsNoOp);
    }
}
