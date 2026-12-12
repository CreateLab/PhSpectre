using System.Text.Json;
using PhSpectre.Masking;
using PhSpectre.Rendering;
using PhSpectre.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class MaskTests
{
    private static Image<Rgb24> Photo(int w = 320, int h = 200)
    {
        var random = new Random(3);
        var image = new Image<Rgb24>(w, h);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            image[x, y] = new Rgb24((byte)(60 + x * 120 / w + random.Next(20)), (byte)(80 + y * 100 / h), (byte)(100 + random.Next(30)));
        return image;
    }

    private static PhotoMask Mask(LocalAdjust adjust, params MaskComponent[] components) =>
        new() { Adjust = adjust, Components = components };

    private static readonly LocalAdjust Brighter = new() { Exposure = 1 };

    private static MaskPlane Plane(PhotoMask mask, int w = 200, int h = 100, IMaskMaps? maps = null) =>
        new MaskCache().Plane(mask, GeometryMap.Identity(w, h), maps)!;

    [Fact]
    public void Softness_BlursTheEdge_AndLeavesTheInsideAlone()
    {
        var hard = Mask(Brighter, new RadialComponent { Cx = 0.5f, Cy = 0.5f, Rx = 0.2f, Ry = 0.2f, Feather = 0 });
        var soft = hard with { Softness = 100 };
        var (sharp, blurred) = (Plane(hard), Plane(soft));
        Assert.Equal(255, blurred.At(100, 50));
        Assert.True(sharp.At(136, 50) == 255 && blurred.At(136, 50) < 255);
        Assert.True(sharp.At(144, 50) == 0 && blurred.At(144, 50) > 0);
    }

    [Fact]
    public void Softness_IsPartOfTheShape_SoTheCachedPlaneIsNotReused()
    {
        var mask = Mask(Brighter, new RadialComponent { Rx = 0.2f, Ry = 0.2f, Feather = 0 });
        Assert.False(mask.SameShape(mask with { Softness = 40 }));
    }

    [Fact]
    public void Softness_SurvivesSaving()
    {
        var set = new MaskSet([Mask(Brighter, new SubjectComponent()) with { Softness = 15 }]);
        var back = JsonSerializer.Deserialize<MaskSet>(JsonSerializer.Serialize(set))!;
        Assert.Equal(15f, back.Items[0].Softness);
    }

    private static void AssertSame(Image<Rgb24> a, Image<Rgb24> b)
    {
        Assert.Equal(a.Size, b.Size);
        for (int y = 0; y < a.Height; y++)
            Assert.True(a.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span
                .SequenceEqual(b.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span), $"Row {y} differs.");
    }

    [Fact]
    public void A_sharpening_mask_leaves_the_grain_as_it_is_elsewhere()
    {
        using var grey = new Image<Rgb24>(600, 400, new Rgb24(128, 128, 128));
        var mask = new PhotoMask
        {
            Adjust = new LocalAdjust { Sharpness = 100, Clarity = 100 },
            Components = [new RadialComponent { Cx = 0.25f, Cy = 0.5f, Rx = 0.2f, Ry = 0.3f, Feather = 0 }]
        };
        using var result = PhotoPipeline.Develop(grey.Clone(), new PhotoAdjust { Grain = 60 }, null, masks: new MaskSet([mask]));

        double Spread(int x0)
        {
            double sum = 0, squares = 0;
            int n = 0;
            for (int y = 150; y < 250; y++)
                for (int x = x0; x < x0 + 100; x++)
                {
                    double v = result[x, y].G;
                    sum += v; squares += v * v; n++;
                }
            return Math.Sqrt(squares / n - sum / n * (sum / n));
        }

        double inside = Spread(100), outside = Spread(420);
        Assert.True(outside > 2, "the grain is missing");
        Assert.InRange(inside / outside, 0.85, 1.15);
    }

    private sealed class Fixed(SourceRaster raster) : IMaskMaps
    {
        public SourceRaster? Raster(MaskComponent component) => raster;
    }

    [Fact]
    public void An_ai_mask_follows_the_picture_through_a_lens_correction()
    {
        const int w = 400, h = 300;
        var values = new byte[w * h];
        using var drawn = new Image<Rgb24>(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if ((x - 330) * (x - 330) + (y - 50) * (y - 50) <= 15 * 15)
                {
                    values[y * w + x] = 255;
                    drawn[x, y] = new Rgb24(255, 255, 255);
                }
        var adjust = new PhotoAdjust { Distortion = 70, KeystoneV = 40 };
        using var warped = LensWarp.For(adjust, w, h).Apply(drawn);
        var mask = new PhotoMask { Components = [new SubjectComponent()] };
        var plane = new MaskCache().Plane(mask, GeometryMap.For(adjust, w, h), new Fixed(new SourceRaster(values, w, h)))!;
        double expected = 0, got = 0, miss = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                expected += warped[x, y].R;
                got += plane.At(x, y);
                miss += Math.Abs(warped[x, y].R - plane.At(x, y));
            }
        Assert.True(miss < expected * 0.15, $"mask off the picture: {miss / expected:P0} of the area differs");
        Assert.InRange(got / expected, 0.9, 1.1);
    }

    private sealed class Halves(float first, float second) : IMaskMaps
    {
        public SourceRaster? Raster(MaskComponent component)
        {
            float value = component is SubjectComponent ? first : second;
            return new SourceRaster([(byte)Math.Round(value * 255)], 1, 1);
        }
    }

    [Theory]
    [InlineData(MaskOp.Add, 1f, 0f, 1f)]
    [InlineData(MaskOp.Add, 0f, 0f, 0f)]
    [InlineData(MaskOp.Add, 0.4f, 0.6f, 0.6f)]
    [InlineData(MaskOp.Subtract, 1f, 1f, 0f)]
    [InlineData(MaskOp.Subtract, 1f, 0f, 1f)]
    [InlineData(MaskOp.Subtract, 0.8f, 0.5f, 0.4f)]
    [InlineData(MaskOp.Intersect, 1f, 1f, 1f)]
    [InlineData(MaskOp.Intersect, 1f, 0f, 0f)]
    [InlineData(MaskOp.Intersect, 0.8f, 0.5f, 0.4f)]
    public void Components_Combine(MaskOp op, float first, float second, float expected)
    {
        var mask = Mask(Brighter, new SubjectComponent(), new PersonComponent { Op = op });
        Assert.InRange(Plane(mask, maps: new Halves(first, second)).At(10, 10), expected * 255 - 2, expected * 255 + 2);
    }

    [Fact]
    public void Inversion_AppliesToAComponentAndToTheMask()
    {
        var maps = new Halves(0.8f, 0.2f);
        var component = Mask(Brighter, new SubjectComponent { Invert = true });
        Assert.InRange(Plane(component, maps: maps).At(5, 5), 49, 53);
        Assert.InRange(Plane(component with { Invert = true }, maps: maps).At(5, 5), 202, 206);
    }

    [Fact]
    public void FirstComponent_IsAlwaysAdd()
    {
        var mask = Mask(Brighter, new SubjectComponent { Op = MaskOp.Subtract }, new PersonComponent { Op = MaskOp.Intersect }).Normalized();
        Assert.Equal(MaskOp.Add, mask.Components[0].Op);
        Assert.Equal(MaskOp.Intersect, mask.Components[1].Op);
        var rest = (mask with { Components = mask.Components.Skip(1).ToArray() }).Normalized();
        Assert.Equal(MaskOp.Add, rest.Components[0].Op);
    }

    [Fact]
    public void Limits_AreEnforced()
    {
        var many = Enumerable.Range(0, 30).Select(_ => (MaskComponent)new SubjectComponent()).ToArray();
        var set = MaskSet.Normalize(new MaskSet(Enumerable.Range(0, 12).Select(_ => Mask(Brighter, many)).ToArray()))!;
        Assert.Equal(MaskSet.MaxMasks, set.Items.Count);
        Assert.Equal(PhotoMask.MaxComponents, set.Items[0].Components.Count);
        Assert.Null(MaskSet.Normalize(new MaskSet([])));
    }

    [Fact]
    public void MissingMap_SkipsTheWholeMask()
    {
        using var photo = Photo();
        using var before = photo.Clone();
        var set = new MaskSet([Mask(Brighter, new SubjectComponent()) with { Invert = true }]);
        MaskRenderer.Apply(photo, set, GeometryMap.Identity(photo.Width, photo.Height));
        AssertSame(before, photo);
    }

    [Fact]
    public void Radial_ValuesAtCharacteristicPoints()
    {
        var mask = Mask(Brighter, new RadialComponent { Cx = 0.5f, Cy = 0.5f, Rx = 0.2f, Ry = 0.1f, Feather = 50 });
        var plane = Plane(mask, 200, 100);
        Assert.Equal(255, plane.At(100, 50));
        Assert.Equal(255, plane.At(115, 50));
        Assert.InRange(plane.At(130, 50), 90, 165);
        Assert.Equal(0, plane.At(142, 50));
        Assert.Equal(0, plane.At(100, 72));
    }

    [Fact]
    public void Radial_RotatesInPixelSpace()
    {
        var turned = Mask(Brighter, new RadialComponent { Rx = 0.2f, Ry = 0.05f, Angle = 90, Feather = 0 });
        var plane = Plane(turned, 200, 100);
        Assert.Equal(255, plane.At(100, 82));
        Assert.Equal(0, plane.At(130, 50));
    }

    [Fact]
    public void Linear_RunsFromOneToZero()
    {
        var plane = Plane(Mask(Brighter, new LinearComponent { X0 = 0.5f, Y0 = 0.2f, X1 = 0.5f, Y1 = 0.8f }), 200, 100);
        Assert.Equal(255, plane.At(30, 10));
        Assert.InRange(plane.At(100, 50), 115, 140);
        Assert.Equal(plane.At(5, 50), plane.At(195, 50));
        Assert.Equal(0, plane.At(100, 90));
    }

    private static BrushStroke Stroke(bool erase, float flow, params (float, float)[] points) =>
        new(StrokePoints.From(points), 0.2f, 0, flow, erase);

    [Fact]
    public void Brush_DoesNotBuildUpInsideOneStroke()
    {
        var once = Mask(Brighter, new BrushComponent { Strokes = [Stroke(false, 50, (0.2f, 0.5f), (0.8f, 0.5f))] });
        var back = Mask(Brighter, new BrushComponent { Strokes = [Stroke(false, 50, (0.2f, 0.5f), (0.8f, 0.5f), (0.2f, 0.5f), (0.8f, 0.5f))] });
        Assert.InRange(Plane(once).At(100, 50), 126, 129);
        Assert.Equal(Plane(once).At(100, 50), Plane(back).At(100, 50));
        var twice = Mask(Brighter, new BrushComponent { Strokes = [once.Components.Cast<BrushComponent>().Single().Strokes[0], Stroke(false, 50, (0.2f, 0.5f), (0.8f, 0.5f))] });
        Assert.InRange(Plane(twice).At(100, 50), 190, 193);
    }

    [Fact]
    public void Brush_ErasesToZero_AndAppendsToACachedGrid()
    {
        var cache = new MaskCache();
        var map = GeometryMap.Identity(200, 100);
        var paint = Stroke(false, 100, (0.2f, 0.5f), (0.8f, 0.5f));
        var mask = Mask(Brighter, new BrushComponent { Strokes = [paint] });
        Assert.Equal(255, cache.Plane(mask, map, null)!.At(100, 50));
        var erased = mask with { Components = [new BrushComponent { Strokes = [paint, Stroke(true, 100, (0.5f, 0.5f))] }] };
        var plane = cache.Plane(erased, map, null)!;
        Assert.Equal(0, plane.At(100, 50));
        Assert.Equal(255, plane.At(50, 50));
        Assert.Equal(255, cache.Plane(mask, map, null)!.At(100, 50));
    }

    [Fact]
    public void Mask_StaysOnTheSameSourcePixelsAfterCropAndRotation()
    {
        var mask = Mask(Brighter, new RadialComponent { Cx = 0.6f, Cy = 0.45f, Rx = 0.1f, Ry = 0.06f, Angle = 20, Feather = 40 });
        var source = new MaskCache().Plane(mask, GeometryMap.Identity(400, 300), null)!;
        var adjust = new PhotoAdjust { Quarter = 1, Straighten = 6, Zoom = 1.3f, PanY = 0.05f };
        var map = GeometryMap.For(adjust, 400, 300);
        var plane = new MaskCache().Plane(mask, map, null)!;
        int checkedPixels = 0;
        for (int y = 0; y < map.Height; y += 3)
        for (int x = 0; x < map.Width; x += 3)
        {
            var (u, v) = map.ToSource(x + 0.5, y + 0.5);
            int sx = (int)(u * 400), sy = (int)(v * 300);
            if (sx is < 1 or > 398 || sy is < 1 or > 298) continue;
            int near = source.At(sx, sy);
            if (near is > 0 and < 255) continue;
            if (Math.Abs(source.At(sx - 1, sy) - near) > 0 || Math.Abs(source.At(sx + 1, sy) - near) > 0
                || Math.Abs(source.At(sx, sy - 1) - near) > 0 || Math.Abs(source.At(sx, sy + 1) - near) > 0) continue;
            Assert.InRange(plane.At(x, y), near - 3, near + 3);
            checkedPixels++;
        }
        Assert.True(checkedPixels > 500);
    }

    [Fact]
    public void InactiveMasks_LeaveTheResultBitForBit()
    {
        var adjust = new PhotoAdjust { Exposure = 0.3f, Straighten = 3, Sharpness = 20 };
        using var plain = PhotoPipeline.Develop(Photo(), adjust, null);
        var radial = new RadialComponent();
        var idle = new MaskSet([
            Mask(Brighter, radial) with { Amount = 0 }, Mask(new LocalAdjust(), radial), Mask(Brighter, radial) with { Enabled = false }
        ]);
        using var masked = PhotoPipeline.Develop(Photo(), adjust, null, masks: idle);
        AssertSame(plain, masked);
    }

    [Fact]
    public void Mask_ChangesOnlyItsArea_AndFullAlphaEqualsTheGlobalTone()
    {
        using var photo = Photo();
        using var before = photo.Clone();
        var adjust = new LocalAdjust { Exposure = 0.5f, Contrast = 20, Saturation = 30, Temperature = -25 };
        var set = new MaskSet([Mask(adjust, new RadialComponent { Rx = 0.2f, Ry = 0.2f, Feather = 0 })]);
        MaskRenderer.Apply(photo, set, GeometryMap.Identity(photo.Width, photo.Height));
        using var global = adjust.ToPhotoAdjust().Render(before);
        Assert.Equal(before[5, 5], photo[5, 5]);
        Assert.Equal(before[310, 190], photo[310, 190]);
        for (int x = 140; x < 180; x++)
        {
            Assert.InRange(photo[x, 100].R, global[x, 100].R - 1, global[x, 100].R + 1);
            Assert.InRange(photo[x, 100].B, global[x, 100].B - 1, global[x, 100].B + 1);
        }
    }

    [Fact]
    public void Sharpening_InBands_MatchesTheWholeFrame()
    {
        using var photo = Photo(300, 900);
        var adjust = new LocalAdjust { Sharpness = 80, Contrast = 15 };
        var everywhere = Mask(adjust, new LinearComponent { X0 = 0.5f, Y0 = 2f, X1 = 0.5f, Y1 = 2f });
        using var expected = adjust.ToPhotoAdjust().Render(photo);
        using var actual = photo.Clone();
        MaskRenderer.Apply(actual, new MaskSet([everywhere]), GeometryMap.Identity(300, 900));
        for (int y = 0; y < 900; y++)
        for (int x = 0; x < 300; x++)
            Assert.True(Math.Abs(expected[x, y].R - actual[x, y].R) <= 1, $"{x},{y}: {expected[x, y]} and {actual[x, y]}");
    }

    private static MaskSet Everything() => MaskSet.Normalize(new MaskSet([
        new PhotoMask
        {
            Name = "Sky", Invert = true, Amount = 0.6f, Adjust = new LocalAdjust { Exposure = -0.4f, Sharpness = 12 },
            Components =
            [
                new LinearComponent { X1 = 0.4f }, new PersonComponent { Op = MaskOp.Subtract, Parts = PersonParts.Hair | PersonParts.Clothes },
                new SkinComponent { Op = MaskOp.Intersect, Parts = SkinParts.Face, Invert = true }, new SubjectComponent(),
                new AreaComponent { Left = 0.1f }, new RadialComponent { Angle = 33, Feather = 12 },
                new BrushComponent { Strokes = [Stroke(false, 70, (0.1f, 0.2f), (0.3333f, 0.9f)), Stroke(true, 100, (-0.2f, 1.2f))] }
            ]
        }
    ]))!;

    private static PhotoEdit Edit(MaskSet? masks) =>
        new(null, 100, true, null, 100, true, null, false, new PhotoAdjust { Exposure = 1 }, Masks: masks);

    [Fact]
    public void Edit_RoundTripsThroughJson()
    {
        var edit = Edit(Everything());
        var back = JsonSerializer.Deserialize<PhotoEdit>(JsonSerializer.Serialize(edit))!;
        Assert.Equal(edit, back);
        Assert.Equal(edit.GetHashCode(), back.GetHashCode());
        Assert.NotEqual(edit, edit with { Masks = null });
        Assert.NotEqual(edit, edit with { Masks = new MaskSet([edit.Masks!.Items[0] with { Amount = 0.5f }]) });
    }

    [Fact]
    public void Edit_WithoutMasksStillLoads()
    {
        var json = JsonSerializer.Serialize(Edit(null)).Replace(",\"Masks\":null", "");
        Assert.DoesNotContain("Masks", json);
        Assert.Null(JsonSerializer.Deserialize<PhotoEdit>(json)!.Masks);
    }

    [Fact]
    public void UnknownComponent_IsSkippedAndReported()
    {
        var json = JsonSerializer.Serialize(Edit(Everything())).Replace("\"type\":\"linear\"", "\"type\":\"colorRange\"");
        var reported = new List<string>();
        MaskSetConverter.Skipped = reported.Add;
        try
        {
            var back = JsonSerializer.Deserialize<PhotoEdit>(json)!;
            var mask = back.Masks!.Items.Single();
            Assert.Equal(6, mask.Components.Count);
            Assert.Equal(MaskOp.Add, mask.Components[0].Op);
            Assert.Single(reported);
        }
        finally { MaskSetConverter.Skipped = null; }
    }

    [Theory]
    [InlineData("{\"Masks\":5}")]
    [InlineData("{\"Masks\":[1,{\"components\":[7,{\"type\":\"brush\",\"strokes\":[{\"points\":\"!!\"}]}]}]}")]
    public void BrokenMasks_NeverThrow(string json)
    {
        var full = JsonSerializer.Serialize(Edit(null)).Replace("\"Masks\":null", json[1..^1]);
        Assert.Equal(1f, JsonSerializer.Deserialize<PhotoEdit>(full)!.Adjust.Exposure);
    }

    [Fact]
    public void PastingSettings_CopiesMasksAndKeepsTargetGeometry()
    {
        var copied = Edit(Everything()).WithGeometryOf(new PhotoAdjust { Quarter = 2 });
        Assert.Equal(2, copied.Adjust.Quarter);
        Assert.Equal(Everything().Items[0].Components, copied.Masks!.Items[0].Components);
    }

    [Fact]
    public void Simplified_KeepsEndsAndStaysWithinTheLimit()
    {
        var points = Enumerable.Range(0, 10000).Select(i => (i / 10000f, 0.5f)).ToArray();
        var simple = StrokePoints.Simplified(points, 1.5, 0.00001f);
        Assert.True(simple.Count <= StrokePoints.MaxPoints);
        Assert.Equal(0f, simple[0].X, 3);
        Assert.Equal(points[^1].Item1, simple[simple.Count - 1].X, 3);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    public void Simplified_TerminatesOnNonPositiveSpacing(float spacing)
    {
        var points = Enumerable.Range(0, 5000).Select(i => (i / 5000f, 0.5f)).ToArray();
        Assert.True(StrokePoints.Simplified(points, 1.0, spacing).Count <= StrokePoints.MaxPoints);
    }

    [Fact]
    public void Smooth_WithEqualEdgesIsAStep()
    {
        Assert.Equal(0f, ToneMath.Smooth(30f, 30f, 10f));
        Assert.Equal(1f, ToneMath.Smooth(30f, 30f, 30f));
    }
}
