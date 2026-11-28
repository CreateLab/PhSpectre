using PhSpectre.ColorGrading;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Xunit;

namespace PhSpecre.Tests;

public class BackgroundTests
{
    private const int W = 640, H = 480, Grid = 64;

    private static Image<Rgb24> Photo()
    {
        var image = new Image<Rgb24>(W, H);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                image[x, y] = x < W / 2
                    ? new Rgb24(40, 200, 60)
                    : (x / 4 + y / 4) % 2 == 0 ? new Rgb24(200, 60, 50) : new Rgb24(50, 60, 190);
        return image;
    }

    private static SkinMask People(Image<Rgb24> photo, double share = 0.5)
    {
        var person = new float[Grid * Grid];
        for (int i = 0; i < person.Length; i++) person[i] = i % Grid < Grid * share ? 1f : 0f;
        return new SkinMask(new float[Grid * Grid], Grid, Grid).WithPeople(person, photo);
    }

    [Fact]
    public void Blur_smooths_what_is_behind_and_leaves_the_person()
    {
        using var photo = Photo();
        using var result = photo.Clone();
        BackgroundBlur.Apply(result, 100, 0, 0, People(photo));

        Assert.Equal(photo[100, 240], result[100, 240]);
        var one = result[480, 240];
        var other = result[484, 240];
        Assert.InRange(Math.Abs(one.R - other.R), 0, 12);
        Assert.InRange(one.G, 50, 70);
    }

    [Fact]
    public void Light_and_saturation_change_the_background_only()
    {
        using var photo = Photo();
        using var result = photo.Clone();
        BackgroundBlur.Apply(result, 0, -100, -100, People(photo));

        Assert.Equal(photo[100, 240], result[100, 240]);
        var p = result[480, 240];
        Assert.InRange(p.R - p.B, -2, 2);
        Assert.True(p.R < photo[480, 240].R);
    }

    [Fact]
    public void Nothing_changes_without_people_or_settings()
    {
        using var photo = Photo();
        using var result = photo.Clone();
        BackgroundBlur.Apply(result, 100, -50, 0, People(photo, share: 0));
        BackgroundBlur.Apply(result, 100, 0, 0, new SkinMask(new float[Grid * Grid], Grid, Grid));
        BackgroundBlur.Apply(result, 0, 0, 0, People(photo));
        for (int x = 0; x < W; x += 7) Assert.Equal(photo[x, 240], result[x, 240]);
    }

    [Fact]
    public void A_piece_matches_the_same_area_of_the_whole_photo()
    {
        using var photo = Photo();
        var mask = People(photo);
        var rect = new Rectangle(240, 120, 200, 160);
        using var whole = photo.Clone();
        BackgroundBlur.Apply(whole, 60, -20, 10, mask);
        using var piece = photo.Clone(c => c.Crop(rect));
        BackgroundBlur.Apply(piece, 60, -20, 10, mask.Piece(rect, W, H));

        for (int y = 0; y < rect.Height; y += 3)
            for (int x = 0; x < rect.Width; x += 3)
            {
                var a = whole[rect.X + x, rect.Y + y];
                var b = piece[x, y];
                Assert.InRange(Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B), 0, 3);
            }
    }

    [Fact]
    public void The_sliders_are_part_of_the_cleaning_and_not_of_a_look()
    {
        var adjust = new PhotoAdjust { BackgroundBlur = 40, BackgroundLight = -10, BackgroundSaturation = -30, Exposure = 1 };
        Assert.True(adjust.HasCleaning);
        Assert.True(adjust.NeedsMask);
        Assert.False(adjust.WithoutCleaning().HasBackground);
        Assert.Equal(40, adjust.CleaningOnly().BackgroundBlur);
        Assert.False(adjust.ToneOnly().HasBackground);

        var look = SavedLook.Parse(SavedLook.Pack("Mine", adjust, null, 1, null, 1));
        Assert.False(look.Adjust.HasBackground);
        Assert.Equal(1f, look.Adjust.Exposure);
    }

    [Fact]
    public void The_pipeline_uses_the_mask_it_is_given()
    {
        using var photo = Photo();
        var mask = People(photo);
        using var result = PhotoPipeline.Develop(photo.Clone(), new PhotoAdjust { BackgroundLight = -100 }, null, mask);
        Assert.Equal(photo[100, 240], result[100, 240]);
        Assert.True(result[480, 240].R < photo[480, 240].R);
    }
}
