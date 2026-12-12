using System.Globalization;
using System.Text;
using System.Text.Json;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class LensProfileTests
{
    private static LensDatabase Database(params string[] lenses) =>
        LensDatabase.Parse(new MemoryStream(Encoding.UTF8.GetBytes($"{{\"lenses\":[{string.Join(",", lenses)}]}}")))!;

    private static string Lens(string names, string mounts, double crop, string model, string distortion, string vignetting = "") =>
        string.Create(CultureInfo.InvariantCulture, $"{{\"n\":[{names}],\"t\":[{mounts}],\"c\":{crop},\"a\":1.5,\"m\":\"{model}\",\"d\":[{distortion}],\"v\":[{vignetting}]}}");

    private static LensShot Shot(string lens, double focal = 35, double aperture = 2.8, double crop = 0, string make = "FUJIFILM") =>
        new(make, lens, focal, aperture, crop);

    private static Image<Rgb24> Flat(int w, int h, byte value) => new(w, h, new Rgb24(value, value, value));

    [Fact]
    public void Ptlens_IsRescaledTheWayLensfunDoes()
    {
        const double a = 0.00729, b = -0.02422, c = 0.02113;
        var db = Database(Lens("\"Test 35mm f/1.4\"", "\"Fujifilm X\"", 1.5, "ptlens", string.Create(CultureInfo.InvariantCulture, $"[35,{a},{b},{c}]")));
        var profile = db.Find(Shot("Test 35mm f/1.4", crop: 1.5))!;
        double d = 1 - a - b - c, q = 1.5 * Math.Sqrt(1.5 * 1.5 + 1) / 1.5;
        Assert.Equal(a * q * q * q / Math.Pow(d, 4), profile.R3, 9);
        Assert.Equal(b * q * q / Math.Pow(d, 3), profile.R2, 9);
        Assert.Equal(c * q / (d * d), profile.R1, 9);
        Assert.Equal(0, profile.R4);
    }

    [Fact]
    public void Poly3AndPoly5_UseTheirOwnTerms()
    {
        var poly3 = Database(Lens("\"Three 24mm\"", "\"Canon EF\"", 1, "poly3", "[24,-0.05]")).Find(Shot("Three 24mm", 24, crop: 1, make: "Canon"))!;
        double q = Math.Sqrt(1.5 * 1.5 + 1);
        Assert.Equal(-0.05 * q * q / Math.Pow(1.05, 3), poly3.R2, 9);
        var poly5 = Database(Lens("\"Five 24mm\"", "\"Canon EF\"", 1, "poly5", "[24,-0.05,0.01]")).Find(Shot("Five 24mm", 24, crop: 1, make: "Canon"))!;
        Assert.Equal(-0.05 * q * q, poly5.R2, 9);
        Assert.Equal(0.01 * Math.Pow(q, 4), poly5.R4, 9);
    }

    [Fact]
    public void ACropBodyOnAFullFrameLens_SeesOnlyTheMiddleOfTheCircle()
    {
        var db = Database(Lens("\"Wide 24mm\"", "\"Canon EF\"", 1, "poly3", "[24,-0.05]", "[24,2.8,-0.5,0,0]"));
        var full = db.Find(Shot("Wide 24mm", 24, crop: 1.0, make: "Canon"))!;
        var crop = db.Find(Shot("Wide 24mm", 24, crop: 1.6, make: "Canon"))!;
        Assert.True(Math.Abs(crop.R2) < Math.Abs(full.R2) / 2);
        Assert.True(Math.Abs(crop.V1) < Math.Abs(full.V1) / 2);
    }

    [Fact]
    public void BetweenTwoFocalLengths_TheTermsAreBlended()
    {
        var db = Database(Lens("\"Zoom 24-70mm f/2.8\"", "\"Canon EF\"", 1, "poly3", "[24,-0.08],[70,0.04]"));
        var wide = db.Find(Shot("Zoom 24-70mm f/2.8", 24, crop: 1, make: "Canon"))!;
        var tele = db.Find(Shot("Zoom 24-70mm f/2.8", 70, crop: 1, make: "Canon"))!;
        var mid = db.Find(Shot("Zoom 24-70mm f/2.8", 47, crop: 1, make: "Canon"))!;
        Assert.True(wide.R2 < mid.R2 && mid.R2 < tele.R2);
        Assert.Equal(wide.R2, db.Find(Shot("Zoom 24-70mm f/2.8", 10, crop: 1, make: "Canon"))!.R2, 12);
    }

    [Theory]
    [InlineData("EF24-70mm f/2.8L II USM", "Canon EF 24-70mm f/2.8L II USM", true)]
    [InlineData("EF24-70mm f/2.8L USM", "Canon EF 24-70mm f/2.8L II USM", false)]
    [InlineData("FE 24-70mm F2.8 GM II", "FE 24-70mm f/2.8 GM", false)]
    [InlineData("FE 24-70mm F2.8 GM", "FE 24-70mm f/2.8 GM", true)]
    [InlineData("35mm F1.4 DG HSM | Art 012", "Sigma 35mm f/1.4 DG HSM | A", true)]
    [InlineData("35mm F1.4 DG HSM | Contemporary 012", "Sigma 35mm f/1.4 DG HSM | A", false)]
    [InlineData("AF-S Nikkor 50mm f/1.8G", "Nikon 50mm f/1.8", false)]
    [InlineData("AF-S Nikkor 50mm f/1.8G", "Nikon AF-S Nikkor 50mm f/1.8G", true)]
    [InlineData("XF35mmF1.4 R", "XF35mmF1.4 R", true)]
    [InlineData("XF50mmF1.0 R WR", "XF35mmF1.4 R", false)]
    [InlineData("TAMRON SP 24-70mm F/2.8 Di VC USD G2 (A032)", "Tamron SP 24-70mm f/2.8 Di VC USD G2", true)]
    [InlineData("TAMRON SP 24-70mm F/2.8 Di VC USD G2", "Tamron SP 24-70mm f/2.8 Di VC USD G2", true)]
    public void TheLensName_IsMatchedStrictly(string exif, string database, bool found)
    {
        var db = Database(Lens($"\"{database}\"", "\"Any\"", 1.5, "poly3", "[35,-0.02]"));
        Assert.Equal(found, db.Find(Shot(exif, 35)) != null);
    }

    [Fact]
    public void TheMountOfTheCamera_BreaksATie()
    {
        var db = Database(
            Lens("\"Sigma 35mm f/1.4 DG HSM | A\"", "\"Canon EF\"", 1, "poly3", "[35,-0.01]"),
            Lens("\"Sigma 35mm f/1.4 DG HSM | A\"", "\"Nikon F AF\"", 1, "poly3", "[35,-0.09]"));
        var nikon = db.Find(Shot("35mm F1.4 DG HSM | Art 012", crop: 1, make: "NIKON CORPORATION"))!;
        var canon = db.Find(Shot("35mm F1.4 DG HSM | Art 012", crop: 1, make: "Canon"))!;
        Assert.True(nikon.R2 < canon.R2);
    }

    [Fact]
    public void WithoutAFocalLengthOrAnAperture_OnlyWhatIsKnownIsCorrected()
    {
        var db = Database(Lens("\"Test 35mm f/1.4\"", "\"Fujifilm X\"", 1.5, "poly3", "[35,-0.02]", "[35,2,-0.4,0,0]"));
        var noAperture = db.Find(Shot("Test 35mm f/1.4", 35, 0, 1.5))!;
        Assert.True(noAperture.Distorts && !noAperture.Vignettes);
        var noFocal = db.Find(Shot("Test 35mm f/1.4", 0, 2, 1.5));
        Assert.Null(noFocal);
    }

    [Fact]
    public void Vignetting_ReadsTheNearestApertures()
    {
        var db = Database(Lens("\"Test 35mm f/1.4\"", "\"Fujifilm X\"", 1.5, "poly3", "[35,-0.02]",
            "[35,1.4,-1.0,0,0],[35,2.8,-0.5,0,0],[35,8,-0.1,0,0]"));
        var open = db.Find(Shot("Test 35mm f/1.4", 35, 1.4, 1.5))!;
        var closed = db.Find(Shot("Test 35mm f/1.4", 35, 8, 1.5))!;
        var between = db.Find(Shot("Test 35mm f/1.4", 35, 2, 1.5))!;
        Assert.Equal(-1.0, open.V1, 9);
        Assert.Equal(-0.1, closed.V1, 9);
        Assert.InRange(between.V1, -1.0, -0.5);
    }

    [Fact]
    public void ABarrelProfile_PullsTheSourceTowardTheMiddle()
    {
        var barrel = new LensProfile("t", 0, -0.08, 0, 0, 0, 0, 0);
        var warp = LensWarp.For(new PhotoAdjust { Profile = barrel }, 600, 400);
        var (u, v) = warp.ToSource(0.95, 0.9);
        Assert.True(Math.Abs(u - 0.5) < 0.45 && Math.Abs(v - 0.5) < 0.4);
        Assert.False(warp.IsIdentity);
    }

    [Fact]
    public void AProfile_AddsToTheDistortionSlider()
    {
        var profile = new LensProfile("t", 0, -0.05, 0, 0, 0, 0, 0);
        var both = LensWarp.For(new PhotoAdjust { Profile = profile, Distortion = 20 }, 300, 200);
        var slider = LensWarp.For(new PhotoAdjust { Distortion = 20 }, 300, 200);
        var alone = LensWarp.For(new PhotoAdjust { Profile = profile }, 300, 200);
        Assert.NotEqual(both, slider);
        Assert.NotEqual(both, alone);
        Assert.NotEqual(slider.ToSource(0.9, 0.9), both.ToSource(0.9, 0.9));
    }

    [Fact]
    public void Brighten_LiftsTheCornersOnly_AndAgreesBetweenTiles()
    {
        var profile = new LensProfile("t", 0, 0, 0, 0, -0.6, 0, 0);
        using var whole = Flat(400, 300, 100);
        profile.Brighten(whole, 0, 0, 400, 300);
        Assert.Equal(100, whole[200, 150].R);
        Assert.True(whole[0, 0].R > 120);
        using var tile = Flat(100, 80, 100);
        profile.Brighten(tile, 300, 220, 400, 300);
        for (int y = 0; y < tile.Height; y += 9)
        for (int x = 0; x < tile.Width; x += 9)
            Assert.Equal(whole[300 + x, 220 + y], tile[x, y]);
    }

    [Fact]
    public void Brighten_LeavesWhiteAndBlackAlone()
    {
        var profile = new LensProfile("t", 0, 0, 0, 0, -0.9, 0, 0);
        using var white = Flat(50, 40, 255);
        profile.Brighten(white, 0, 0, 50, 40);
        Assert.Equal(255, white[0, 0].R);
        using var black = Flat(50, 40, 0);
        profile.Brighten(black, 0, 0, 50, 40);
        Assert.Equal(0, black[0, 0].R);
    }

    [Fact]
    public void ANonsenseProfile_IsDropped()
    {
        Assert.Null(new PhotoAdjust { Profile = new LensProfile("t", 0, double.NaN, 0, 0, 0, 0, 0) }.Normalized().Profile);
        Assert.Null(new PhotoAdjust { Profile = new LensProfile("t", 0, 0, 0, 0, 0, 0, 0) }.Normalized().Profile);
        Assert.Null(new PhotoAdjust { Profile = new LensProfile("t", 0, 400, 0, 0, 0, 0, 0) }.Normalized().Profile);
        var folded = new PhotoAdjust { Profile = new LensProfile("t", 0, -2, 0, 0, -0.3, 0, 0) }.Normalized().Profile!;
        Assert.False(folded.Distorts);
        Assert.True(folded.Vignettes);
    }

    [Fact]
    public void AProfile_CountsAsAnEditAndSurvivesTheEditStoreFormat()
    {
        var adjust = new PhotoAdjust { Profile = new LensProfile("XF 35mm f/1.4 R", 0.03, -0.07, 0.04, 0, -0.5, 0.2, 0) };
        Assert.False(adjust.IsNoOp);
        Assert.True(adjust.HasLens && adjust.HasLensProfile);
        Assert.False(new PhotoAdjust { Profile = new LensProfile("t", 0, 0, 0, 0, -0.5, 0, 0) }.HasLens);
        Assert.False(new PhotoAdjust { Profile = new LensProfile("t", 0, 0, 0, 0, -0.5, 0, 0) }.IsNoOp);
        var back = JsonSerializer.Deserialize<PhotoAdjust>(JsonSerializer.Serialize(adjust))!;
        Assert.Equal(adjust.Profile, back.Profile);
        Assert.Null(JsonSerializer.Deserialize<PhotoAdjust>("{}")!.Profile);
    }

    [Fact]
    public void TheShippedDatabase_FindsRealLenses()
    {
        var db = LensDatabase.Shared;
        Assert.NotNull(db);
        Assert.True(db.Count > 500);
        var fuji = db.Find(Shot("XF35mmF1.4 R", 35, 2.8, 1.52))!;
        Assert.Contains("35mm", fuji.Name);
        Assert.True(fuji.Distorts && fuji.Vignettes);
        var sony = db.Find(Shot("FE 24-70mm F2.8 GM", 24, 2.8, 1.0, "SONY"))!;
        Assert.True(sony.R2 < 0);
        Assert.Null(db.Find(Shot("Some Unknown Lens 17-55mm F2.8", 24)));
    }
}
