using PhSpectre.ColorGrading;
using PhSpectre.Masking;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Xunit;

namespace PhSpecre.Tests;

public class ZoomTests
{
    private static Image<Rgb24> Photo(int w = 1100, int h = 800)
    {
        var random = new Random(11);
        var image = new Image<Rgb24>(w, h);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int light = (x / 90 + y / 70) % 3 * 70 + 40;
            image[x, y] = new Rgb24((byte)(light + random.Next(30)), (byte)(light * 3 / 4 + random.Next(20)), (byte)(220 - light / 2));
        }
        return image;
    }

    private static MaskSet Masks() => new([
        new PhotoMask
        {
            Adjust = new LocalAdjust { Exposure = 0.6f, Sharpness = 40, Saturation = -30 },
            Components = [new RadialComponent { Cx = 0.45f, Cy = 0.55f, Rx = 0.3f, Ry = 0.2f, Angle = 25 }]
        },
        new PhotoMask
        {
            Adjust = new LocalAdjust { Temperature = 40 },
            Components =
            [
                new LinearComponent(),
                new BrushComponent { Strokes = [new BrushStroke(StrokePoints.From([(0.2f, 0.8f), (0.8f, 0.3f)]), 0.2f, 60, 80, false)] }
            ]
        }
    ]);

    private static (double Mean, int Worst) Difference(Image<Rgb24> whole, Image<Rgb24> part, Rectangle at)
    {
        double sum = 0;
        int worst = 0;
        for (int y = 0; y < part.Height; y++)
        for (int x = 0; x < part.Width; x++)
        {
            var a = whole[at.X + x, at.Y + y];
            var b = part[x, y];
            int d = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
            sum += d;
            worst = Math.Max(worst, d);
        }
        return (sum / (part.Width * part.Height), worst);
    }

    private static void AssertPartsMatch(PhotoAdjust adjust, GradeStack? look, MaskSet? masks, double mean, int worst)
    {
        using var photo = Photo();
        var lights = new LightLog();
        using var whole = PhotoPipeline.Develop(photo.Clone(), adjust, look, masks: masks);
        using var recording = adjust.Render(photo, frame: FramePart.Whole(lights));
        var size = whole.Size;
        foreach (var at in new[]
                 {
                     new Rectangle(0, 0, 200, 160), new Rectangle(size.Width / 3, size.Height / 3, 240, 200),
                     new Rectangle(size.Width - 150, size.Height - 120, 150, 120)
                 })
        {
            using var part = PhotoPart.Render(photo, at, new PartJob(adjust, look) { Masks = masks, Lights = lights });
            var difference = Difference(whole, part, at);
            Assert.True(difference.Mean <= mean && difference.Worst <= worst, $"{at}: mean {difference.Mean:0.000}, worst {difference.Worst}");
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Part_MatchesTheWholeRender_WithoutStraighten(int quarter)
    {
        var adjust = new PhotoAdjust
        {
            Quarter = quarter, Zoom = 1.2f, PanX = 0.05f, Exposure = 0.3f, Contrast = 15, Sharpness = 50, Vignette = -40, Grain = 30
        };
        AssertPartsMatch(adjust, null, Masks(), 0.05, 2);
    }

    [Fact]
    public void Part_MatchesTheWholeRender_WithStraighten()
    {
        var adjust = new PhotoAdjust { Straighten = 5.5f, Aspect = 1.0, Exposure = -0.2f, Vignette = 30, Glow = 40, Halation = 30 };
        AssertPartsMatch(adjust, null, Masks(), 1.0, 12);
    }

    [Fact]
    public void Part_MatchesTheWholeRender_WithLens()
    {
        var adjust = new PhotoAdjust { Distortion = 40, KeystoneV = -30, KeystoneH = 20, Exposure = 0.2f };
        AssertPartsMatch(adjust, null, Masks(), 0.05, 2);
    }

    [Fact]
    public void Part_MatchesTheWholeRender_WithALensProfile()
    {
        var adjust = new PhotoAdjust { Profile = new LensProfile("t", 0.02, -0.06, 0.03, 0, -0.5, 0.2, 0), Exposure = 0.1f, Zoom = 1.1f };
        AssertPartsMatch(adjust, null, Masks(), 0.05, 2);
    }

    [Fact]
    public void Part_MatchesTheWholeRender_WithLensAndStraighten()
    {
        var adjust = new PhotoAdjust { Distortion = -35, KeystoneV = 25, Straighten = 3f, Aspect = 1.0, Quarter = 1, FlipHorizontal = true };
        AssertPartsMatch(adjust, null, null, 0.05, 2);
    }

    [Fact]
    public void Part_MatchesNoiseReductionAndAPresetLook()
    {
        var look = new GradeStack { Preset = LrPreset.FromSettings(new Dictionary<string, float>
        {
            ["Exposure2012"] = 0.2f, ["Sharpness"] = 60, ["PostCropVignetteAmount"] = -30, ["GrainAmount"] = 25
        }, new Dictionary<string, (float, float)[]>()) };
        AssertPartsMatch(new PhotoAdjust { NoiseLuma = 50, NoiseColor = 40, Contrast = 10 }, null, null, 0.1, 3);
        using var photo = Photo();
        var at = new Rectangle(400, 300, 256, 256);
        using var whole = PhotoPipeline.Develop(photo.Clone(), new PhotoAdjust { Contrast = 10 }, look);
        using var part = PhotoPart.Render(photo, at, new PartJob(new PhotoAdjust { Contrast = 10 }, look));
        var difference = Difference(whole, part, at);
        Assert.True(difference.Worst <= 2, $"worst {difference.Worst}");
    }

    [Fact]
    public void Part_MatchesTheWholeRender_WithClarityAndDehaze()
    {
        var adjust = new PhotoAdjust { Clarity = 70, Dehaze = 60, Texture = 30 };
        var masks = new MaskSet([
            new PhotoMask
            {
                Adjust = new LocalAdjust { Clarity = 80 },
                Components = [new RadialComponent { Cx = 0.4f, Cy = 0.45f, Rx = 0.35f, Ry = 0.3f }]
            }
        ]);
        AssertPartsMatch(adjust, null, masks, 0.05, 2);
    }

    [Fact]
    public void Part_MatchesTheWholeRender_WithASavedLookFullOfDetail()
    {
        var look = new GradeStack
        {
            Saved = new SavedLook { Name = "Crisp", Adjust = new PhotoAdjust { Clarity = 60, Texture = 50, Defringe = 60, Dehaze = 40, Sharpness = 40 } }
        };
        AssertPartsMatch(new PhotoAdjust { Dehaze = 50, Clarity = 40 }, look, null, 0.05, 2);
    }

    [Fact]
    public void NeighbouringParts_HaveNoSeam()
    {
        using var photo = Photo();
        var job = new PartJob(new PhotoAdjust { Straighten = 3, Sharpness = 60 }) { Masks = Masks() };
        using var both = PhotoPart.Render(photo, new Rectangle(100, 100, 400, 200), job);
        using var left = PhotoPart.Render(photo, new Rectangle(100, 100, 200, 200), job);
        using var right = PhotoPart.Render(photo, new Rectangle(300, 100, 200, 200), job);
        Assert.True(Difference(both, left, new Rectangle(0, 0, 200, 200)).Worst <= 2);
        Assert.True(Difference(both, right, new Rectangle(200, 0, 200, 200)).Worst <= 2);
    }

    private static readonly ViewSpace Space = new(800, 600, 6000, 4000, 20, 10, 20, 50);

    [Fact]
    public void View_FitsInsideTheMargins()
    {
        var picture = ViewState.Fitted.Picture(Space);
        Assert.Equal(760, picture.Width, 2);
        Assert.Equal(20, picture.Left, 2);
        Assert.Equal(280, (picture.Top + picture.Bottom) / 2, 2);
    }

    [Fact]
    public void View_ZoomKeepsThePointUnderTheCursor()
    {
        var zoomed = ViewState.Fitted.ZoomAt(Space, 4, 600, 200);
        var before = ViewState.Fitted.ToImage(Space, 600, 200);
        var after = zoomed.ToImage(Space, 600, 200);
        Assert.Equal(before.X, after.X, 6);
        Assert.Equal(before.Y, after.Y, 6);
        var (sx, sy) = zoomed.ToScreen(Space, after.X, after.Y);
        Assert.Equal(600, sx, 6);
        Assert.Equal(200, sy, 6);
    }

    [Fact]
    public void View_LeavesNoGapAndLimitsTheZoom()
    {
        var far = ViewState.Fitted.ZoomAt(Space, 1000, 400, 300).Pan(Space, 100000, -100000);
        Assert.Equal(Space.MaxZoom, far.Zoom, 6);
        var picture = far.Picture(Space);
        Assert.Equal(0, picture.Left, 2);
        Assert.Equal(600, picture.Bottom, 2);
        Assert.Equal(ViewState.Fitted, far.ZoomAt(Space, 0.2, 100, 100));
        Assert.Equal(1, Space.ActualZoom * Space.Fit, 6);
    }

    [Fact]
    public void Tiles_CoverTheVisibleAreaFromTheMiddle()
    {
        var tiles = TileGrid.Visible(new RectangleF(0.25f, 0.25f, 0.5f, 0.5f), new Size(6000, 4000));
        Assert.All(tiles, t => Assert.True(t.X % TileGrid.Side == 0 && t.Right <= 6000 && t.Bottom <= 4000));
        Assert.True(tiles.Min(t => t.X) <= 1500 && tiles.Max(t => t.Right) >= 4500);
        Assert.True(tiles[0].Contains(3000, 2000) || tiles[1].Contains(3000, 2000));
        Assert.Equal(tiles.Count, tiles.Distinct().Count());
    }

    [Fact]
    public void TileCache_EvictsTheOldestUnwanted()
    {
        var gone = new List<string>();
        var cache = new TileCache<string>(30, gone.Add);
        var a = new Rectangle(0, 0, 1, 1);
        var b = new Rectangle(1, 0, 1, 1);
        var c = new Rectangle(2, 0, 1, 1);
        var d = new Rectangle(3, 0, 1, 1);
        cache.Add(a, "a", 10);
        cache.Add(b, "b", 10);
        cache.Add(c, "c", 10);
        Assert.True(cache.TryGet(a, out _));
        cache.Add(d, "d", 10, [b]);
        Assert.Equal(["c"], gone);
        cache.Clear();
        Assert.Equal(4, gone.Count);
    }

    [Fact]
    public void Gesture_SecondFingerCancelsTheToolAndPinches()
    {
        var gesture = new ViewGesture();
        Assert.Equal(GestureStep.ToolBegin, gesture.Down(1, 100, 100, true).Step);
        Assert.Equal(GestureStep.ToolMove, gesture.Move(1, 110, 100).Step);
        Assert.Equal(GestureStep.ToolCancel, gesture.Down(2, 210, 100, true).Step);
        var pinch = gesture.Move(2, 310, 100);
        Assert.Equal(GestureStep.Pinch, pinch.Step);
        Assert.Equal(2, pinch.Scale, 6);
        Assert.Equal(50, pinch.Dx, 6);
        Assert.Equal(GestureStep.None, gesture.Up(2).Step);
        Assert.Equal(GestureStep.Pan, gesture.Move(1, 120, 100).Step);
        Assert.Equal(GestureStep.None, gesture.Up(1).Step);
        Assert.Equal(GestureStep.ToolBegin, gesture.Down(3, 0, 0, true).Step);
        Assert.Equal(GestureStep.ToolEnd, gesture.Up(3).Step);
    }
}
