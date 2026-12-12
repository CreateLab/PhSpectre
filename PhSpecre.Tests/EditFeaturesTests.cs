using System.Text.Json.Nodes;
using PhSpectre.ColorGrading;
using PhSpectre.Rendering;
using PhSpectre.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public sealed class EditFeaturesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phspectre-edit").FullName;

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static Image<Rgb24> Photo(int w = 320, int h = 214)
    {
        var img = new Image<Rgb24>(w, h);
        var random = new Random(3);
        img.ProcessPixelRows(a =>
        {
            for (int y = 0; y < a.Height; y++)
            {
                var row = a.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                    row[x] = new Rgb24((byte)(x * 255 / w), (byte)(y * 255 / h), (byte)random.Next(256));
            }
        });
        return img;
    }

    private static void Same(Image<Rgb24> expected, Image<Rgb24> actual, int tolerance = 0)
    {
        Assert.Equal(expected.Size, actual.Size);
        for (int y = 0; y < expected.Height; y++)
            for (int x = 0; x < expected.Width; x++)
            {
                var a = expected[x, y];
                var b = actual[x, y];
                int off = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
                Assert.True(off <= tolerance, $"({x},{y}): {a} against {b}");
            }
    }

    private static bool Differs(Image<Rgb24> a, Image<Rgb24> b)
    {
        for (int y = 0; y < a.Height; y++)
            for (int x = 0; x < a.Width; x++)
                if (!a[x, y].Equals(b[x, y])) return true;
        return false;
    }

    private static string Preset(string settings) =>
        "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">" +
        $"<rdf:Description xmlns:crs=\"http://ns.adobe.com/camera-raw-settings/1.0/\" {settings}/></rdf:RDF></x:xmpmeta>";

    private static readonly string Warm = Preset("crs:Exposure2012=\"0.3\" crs:Temperature=\"20\" crs:LuminanceSmoothing=\"40\" crs:Sharpness=\"40\"");

    private static string Cube()
    {
        var text = new System.Text.StringBuilder("LUT_3D_SIZE 2\n");
        for (int b = 0; b < 2; b++)
            for (int g = 0; g < 2; g++)
                for (int r = 0; r < 2; r++)
                    text.Append(System.Globalization.CultureInfo.InvariantCulture, $"{r * 0.9} {g} {b * 0.8 + 0.1}\n");
        return text.ToString();
    }

    [Fact]
    public void Export_keeps_date_and_camera_and_drops_the_place()
    {
        var source = Path.Combine(_dir, "source.jpg");
        using (var img = Photo())
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Model, "X-T5");
            exif.SetValue(ExifTag.DateTimeOriginal, "2026:05:01 10:20:30");
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            exif.SetValue(ExifTag.GPSLatitudeRef, "N");
            exif.SetValue(ExifTag.GPSLatitude, [new Rational(55, 1), new Rational(45, 1), new Rational(0, 1)]);
            img.Metadata.ExifProfile = exif;
            img.SaveAsJpeg(source);
        }

        var saved = Path.Combine(_dir, "saved.jpg");
        using (var result = new Image<Rgb24>(100, 50))
        {
            ExportMetadata.Carry(source, result);
            result.SaveAsJpeg(saved);
        }

        var kept = Image.Identify(saved).Metadata.ExifProfile!;
        Assert.True(kept.TryGetValue(ExifTag.Model, out var model));
        Assert.Equal("X-T5", model!.Value);
        Assert.True(kept.TryGetValue(ExifTag.DateTimeOriginal, out var date));
        Assert.Equal("2026:05:01 10:20:30", date!.Value);
        Assert.True(kept.TryGetValue(ExifTag.Orientation, out var orientation));
        Assert.Equal((ushort)1, orientation!.Value);
        Assert.DoesNotContain(kept.Values, v => v.Tag.ToString().StartsWith("GPS", StringComparison.Ordinal));
        Assert.True(kept.TryGetValue(ExifTag.PixelXDimension, out var width));
        Assert.Equal(100u, (uint)width!.Value);
    }

    [Theory]
    [InlineData(".jpg")]
    [InlineData(".png")]
    public void The_edit_settings_travel_inside_the_exported_file(string extension)
    {
        var source = Path.Combine(_dir, "plain.jpg");
        using (var img = Photo()) img.SaveAsJpeg(source);
        var adjust = new PhotoAdjust { AiDenoise = 70, Sharpness = 39 };
        var note = new ExportSettingsNote("1.2.3", "Windows", adjust, [new ExportedLook("Look", 80)], true, true, 2, "JPEG", 95, "Original");

        var saved = Path.Combine(_dir, "noted" + extension);
        using (var result = Photo())
        {
            ExportMetadata.Carry(source, result, note: note);
            result.Save(saved);
        }

        var read = JsonNode.Parse(ExportSettingsNote.Read(Image.Identify(saved).Metadata.XmpProfile)!)!;
        Assert.Equal(["AiDenoise", "Sharpness"], read["Adjust"]!.AsObject().Select(p => p.Key).Order());
        Assert.Equal("Look", (string?)read["Looks"]![0]!["Name"]);
        Assert.Equal(95, (int?)read["Quality"]);
    }

    [Fact]
    public void A_source_without_metadata_leaves_none_behind()
    {
        var source = Path.Combine(_dir, "plain.jpg");
        using (var img = Photo()) img.SaveAsJpeg(source);
        using var result = Photo();
        result.Metadata.ExifProfile = new ExifProfile();
        result.Metadata.ExifProfile.SetValue(ExifTag.GPSLatitudeRef, "N");
        ExportMetadata.Carry(source, result);
        Assert.Null(result.Metadata.ExifProfile);
    }

    private static PhotoEdit Edit(PhotoAdjust? adjust = null) =>
        new("p", 80, true, null, 100, true, new PhotoFrame(), false, adjust ?? new PhotoAdjust { Exposure = 0.5f });

    [Fact]
    public void Edits_come_back_after_a_restart()
    {
        var file = Path.Combine(_dir, "edits.json");
        var mix = new ColorMix().WithBand(1, 0, -60).WithCurve(0, [new(0, 20), new(128, 128), new(255, 255)]);
        var edit = Edit(new PhotoAdjust { Quarter = 1, Aspect = 1.5, Mix = mix }) with { SavedId = "s", SavedStrength = 40 };
        new PhotoEditStore(file).Set("a", edit);

        var read = new PhotoEditStore(file).Get("a");
        Assert.Equal(edit, read);
        Assert.Null(new PhotoEditStore(file).Get("b"));
    }

    [Fact]
    public void An_unreadable_edit_file_is_kept_aside()
    {
        var file = Path.Combine(_dir, "edits.json");
        File.WriteAllText(file, "{ not json");
        var store = new PhotoEditStore(file);
        store.Set("a", Edit());
        Assert.True(File.Exists(file + ".bad"));
        Assert.NotNull(new PhotoEditStore(file).Get("a"));
    }

    [Fact]
    public void A_copy_of_a_photo_has_the_same_key()
    {
        var first = Path.Combine(_dir, "one.jpg");
        var second = Path.Combine(_dir, "copy-with-another-name.jpg");
        using (var img = Photo()) img.SaveAsJpeg(first);
        File.Copy(first, second);
        Assert.Equal(PhotoEditStore.KeyFor(first, "IMG_1.jpg"), PhotoEditStore.KeyFor(second, "IMG_1.jpg"));
        Assert.NotEqual(PhotoEditStore.KeyFor(first, "IMG_1.jpg"), PhotoEditStore.KeyFor(second, "IMG_2.jpg"));
    }

    [Fact]
    public void Pasted_settings_keep_the_crop_of_the_photo()
    {
        var copied = Edit(new PhotoAdjust { Exposure = 1, Quarter = 2, Zoom = 2 });
        var pasted = copied.WithGeometryOf(new PhotoAdjust { Quarter = 1, Aspect = 1 });
        Assert.Equal(1f, pasted.Adjust.Exposure);
        Assert.Equal(1, pasted.Adjust.Quarter);
        Assert.Equal(1.0, pasted.Adjust.Aspect);
        Assert.Equal(1f, pasted.Adjust.Zoom);
    }

    [Fact]
    public void Developing_takes_over_the_photo_and_matches_the_separate_steps()
    {
        var untouched = Photo();
        using (var same = PhotoPipeline.Develop(untouched, null, null)) Assert.Same(untouched, same);

        var adjust = new PhotoAdjust { Exposure = 0.4f, Contrast = 20, Quarter = 1 };
        var stack = new GradeStack { Preset = LrPreset.Parse(Warm), Lut = CubeLut.Parse(Cube()) };
        using var source = Photo();
        using var cleanedAndTurned = adjust.Render(source, alsoClean: i => stack.Clean(i));
        stack.Apply(cleanedAndTurned, clean: false);
        using var developed = PhotoPipeline.Develop(source.Clone(), adjust, stack);
        Same(cleanedAndTurned, developed);
    }

    [Fact]
    public void A_preset_gives_the_same_picture_the_second_time()
    {
        var preset = LrPreset.Parse(Warm);
        using var first = Photo();
        using var second = Photo();
        LrPresetApplier.Apply(first, preset);
        LrPresetApplier.Apply(second, preset);
        Same(first, second);
    }

    [Theory]
    [InlineData(true, 0f, 0f, 0f)]
    [InlineData(false, 0.35f, 0f, 0f)]
    [InlineData(false, -0.4f, 0.5f, 0.3f)]
    [InlineData(true, 0f, -0.8f, -0.6f)]
    public void The_vector_tone_pass_matches_the_one_pixel_pass(bool linear, float light, float saturation, float vibrance)
    {
        var settings = new ToneMath.ToneSettings(linear ? new System.Numerics.Vector3(1.4f, 1.2f, 0.9f) : System.Numerics.Vector3.One,
            linear, light != 0f, saturation != 0f || vibrance != 0f, light, -light, light, light / 2, -light / 2, saturation, vibrance);
        var random = new Random(5);
        var fast = new Rgb24[4001];
        for (int i = 0; i < fast.Length; i++) fast[i] = new Rgb24((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
        fast[0] = new Rgb24(0, 0, 0);
        fast[1] = new Rgb24(255, 255, 255);
        var reference = (Rgb24[])fast.Clone();

        ToneMath.ToneRow(fast, settings);
        ToneMath.ToneRow(reference, settings with { Portable = true });

        for (int i = 0; i < fast.Length; i++)
        {
            var (a, b) = (reference[i], fast[i]);
            Assert.True(Math.Abs(a.R - b.R) <= 1 && Math.Abs(a.G - b.G) <= 1 && Math.Abs(a.B - b.B) <= 1, $"{i}: {a} against {b}");
        }
    }

    [Fact]
    public void An_untouched_mix_is_no_adjustment()
    {
        Assert.True(new PhotoAdjust { Mix = new ColorMix() }.Normalized().Mix == null);
        Assert.True(new PhotoAdjust { Mix = new ColorMix() }.IsNoOp);
        var pointed = new PhotoAdjust { Mix = new ColorMix().WithCurve(0, [new(0, 0), new(100, 100), new(255, 255)]) };
        Assert.NotNull(pointed.Normalized().Mix);
        Assert.True(pointed.IsNoOp);
    }

    [Fact]
    public void Equal_mixes_are_equal_adjustments()
    {
        PhotoAdjust Make() => new() { Mix = new ColorMix().WithBand(0, 2, 30) };
        Assert.Equal(Make(), Make());
        Assert.Equal(Make().ToString(), Make().ToString());
        Assert.NotEqual(Make().ToString(), new PhotoAdjust { Mix = new ColorMix().WithBand(0, 2, 31) }.ToString());
    }

    [Fact]
    public void Colour_ranges_and_curves_change_what_they_name()
    {
        using var source = new Image<Rgb24>(4, 4, new Rgb24(200, 40, 40));
        using var grey = new PhotoAdjust { Mix = new ColorMix().WithBand(1, 0, -100) }.Render(source);
        Assert.True(Math.Abs(grey[0, 0].R - grey[0, 0].G) < 6, grey[0, 0].ToString());

        using var other = new PhotoAdjust { Mix = new ColorMix().WithBand(1, 5, -100) }.Render(source);
        Same(source, other, tolerance: 2);

        using var darker = new PhotoAdjust { Mix = new ColorMix().WithCurve(1, [new(0, 0), new(255, 128)]) }.Render(source);
        Assert.InRange(darker[0, 0].R, 95, 106);
        Assert.InRange(darker[0, 0].G, 38, 42);
    }

    [Fact]
    public void Wrong_values_of_a_mix_are_pulled_into_range()
    {
        var mix = ColorMix.Normalize(new ColorMix { Hue = [500f], Master = [new(300, -5), new(0, float.NaN), new(10, 10)] })!;
        Assert.Equal(ColorMix.Bands, mix.Hue.Count);
        Assert.Equal(100f, mix.Hue[0]);
        Assert.Equal([new CurvePoint(10, 10), new CurvePoint(255, 0)], mix.Master);
    }

    private static readonly PhotoAdjust Sliders = new()
    {
        Exposure = 0.3f, Contrast = 15, Saturation = 10, Sharpness = 30, Vignette = -20, Grain = 15, NoiseLuma = 20, Quarter = 1,
        Mix = new ColorMix().WithBand(0, 5, 40),
    };

    [Fact]
    public void A_saved_look_repeats_the_picture_it_was_saved_from()
    {
        var preset = System.Text.Encoding.UTF8.GetBytes(Warm);
        var lut = System.Text.Encoding.UTF8.GetBytes(Cube());
        var look = SavedLook.Parse(SavedLook.Pack("Evening", Sliders, preset, 0.8f, lut, 0.6f));
        Assert.Equal("Evening", look.Name);
        Assert.Equal(0, look.Adjust.Quarter);

        var stack = new GradeStack { Preset = LrPreset.Parse(Warm), PresetStrength = 0.8f, Lut = CubeLut.Parse(Cube()), LutStrength = 0.6f };
        using var source = Photo();
        var turned = new PhotoAdjust { Quarter = 1 };
        using var original = PhotoPipeline.Develop(source.Clone(), Sliders, stack);
        using var repeated = PhotoPipeline.Develop(source.Clone(), turned, new GradeStack { Saved = look });
        Same(original, repeated);

        using var half = PhotoPipeline.Develop(source.Clone(), turned, new GradeStack { Saved = look, SavedStrength = 0.5f });
        Assert.True(Differs(half, repeated));
    }

    [Fact]
    public void The_library_stores_shares_and_loads_saved_looks()
    {
        var library = new GradeLibrary(Path.Combine(_dir, "library"));
        var file = SavedLook.Pack("Mine", new PhotoAdjust { Exposure = 1 }, null, 1, null, 1);
        var added = library.Add("Mine", file);
        Assert.Null(added.Error);
        Assert.Equal(GradeKind.Look, added.Entry!.Kind);
        Assert.Equal("Mine", added.Entry.Name);

        var reopened = new GradeLibrary(Path.Combine(_dir, "library"));
        var entry = Assert.Single(reopened.Query(GradeKind.Look));
        Assert.Equal(1f, reopened.LoadSaved(entry).Adjust.Exposure);

        var shared = Path.Combine(_dir, "shared.phlook");
        File.WriteAllBytes(shared, reopened.ReadBytes(entry));
        Assert.Null(new GradeLibrary(Path.Combine(_dir, "other")).Import(shared).Error);
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 3 })]
    [InlineData(new byte[0])]
    public void Junk_is_not_a_look(byte[] data)
    {
        Assert.Throws<FormatException>(() => SavedLook.Parse(data));
        var path = Path.Combine(_dir, "junk.phlook");
        File.WriteAllBytes(path, data);
        Assert.NotNull(new GradeLibrary(Path.Combine(_dir, "junk-library")).Import(path).Error);
    }
}
