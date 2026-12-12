using PhSpectre.Masking;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

[CollectionDefinition(nameof(Segmenters), DisableParallelization = true)]
public sealed class Segmenters;

[Collection(nameof(Segmenters))]
public sealed class MaskSourcesTests : IDisposable
{
    private const int W = 400, H = 300;

    private readonly ISkinSegmenter? _skin = SkinRetouch.Segmenter;
    private readonly ISubjectSegmenter? _subject = SubjectSegmentation.Current;

    public void Dispose()
    {
        SkinRetouch.Segmenter = _skin;
        SubjectSegmentation.Current = _subject;
    }

    private static Image<Rgb24> Photo()
    {
        var image = new Image<Rgb24>(W, H, new Rgb24(40, 90, 160));
        for (int y = 60; y < 240; y++)
        for (int x = 120; x < 280; x++)
            image[x, y] = y < 120 ? new Rgb24(60, 40, 20) : new Rgb24(220, 170, 140);
        return image;
    }

    private sealed class People(float share = 1f) : ISkinSegmenter
    {
        public int Runs;

        public SkinMask Segment(Image<Rgb24> photo)
        {
            Runs++;
            var planes = Enumerable.Range(0, SegmentationResult.Classes).Select(_ => new float[64 * 64]).ToArray();
            for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                bool person = share > 0 && x >= 19 && x < 45 && y >= 13 && y < 51;
                var which = !person ? PersonClass.Background : y < 26 ? PersonClass.Hair : PersonClass.FaceSkin;
                planes[(int)which][y * 64 + x] = 1f;
            }
            var result = new SegmentationResult(planes, 64, 64);
            return new SkinMask(planes[(int)PersonClass.FaceSkin], 64, 64)
                .WithPeople(MaskSources.Parts(result, PersonParts.All), photo).WithClasses(result);
        }
    }

    private sealed class Object(bool found = true) : ISubjectSegmenter
    {
        public int Runs;

        public SubjectMap Segment(Image<Rgb24> photo)
        {
            Runs++;
            var values = new float[32 * 32];
            for (int y = 8; y < 24; y++)
            for (int x = 8; x < 24; x++)
                values[y * 32 + x] = found ? 1f : 0f;
            return new SubjectMap(values, 32, 32);
        }
    }

    private static PhotoMask Mask(params MaskComponent[] components) => new() { Adjust = new LocalAdjust { Exposure = 1 }, Components = components };

    private static MaskSet Set(params MaskComponent[] components) => new([Mask(components)]);

    private static float At(MaskSources sources, MaskComponent component, int x, int y) =>
        sources.Raster(component)!.At((x + 0.5) / W, (y + 0.5) / H);

    private sealed class Broken : ISubjectSegmenter
    {
        public int Runs;

        public SubjectMap Segment(Image<Rgb24> photo)
        {
            Runs++;
            throw new InvalidOperationException("model failed");
        }
    }

    [Fact]
    public void A_failing_model_is_tried_once_per_photo_and_reported()
    {
        var broken = new Broken();
        SubjectSegmentation.Current = broken;
        using var photo = Photo();
        var sources = new MaskSources(photo);
        var set = Set(new SubjectComponent());

        sources.Prepare(set);
        Assert.False(sources.IsPending(set));
        sources.Prepare(set);

        Assert.Equal(1, broken.Runs);
        Assert.Equal(AiStatus.Unavailable, sources.Status(new SubjectComponent()));
        Assert.IsType<InvalidOperationException>(sources.TakeFailure());
        Assert.Null(sources.TakeFailure());
    }

    [Fact]
    public void PersonAndSkin_ShareOneRun_AndFollowTheirParts()
    {
        var model = new People();
        SkinRetouch.Segmenter = model;
        using var photo = Photo();
        var sources = new MaskSources(photo);
        var person = new PersonComponent();
        var hair = new PersonComponent { Parts = PersonParts.Hair };
        var skin = new SkinComponent();
        Assert.Equal(AiStatus.Pending, sources.Status(person));
        Assert.True(sources.Prepare(Set(person, hair with { Op = MaskOp.Subtract }, skin)));
        Assert.False(sources.Prepare(Set(person, skin)));
        Assert.NotNull(sources.Skin());
        Assert.Equal(1, model.Runs);
        Assert.Equal(AiStatus.Ready, sources.Status(hair with { Invert = true }));
        Assert.True(At(sources, person, 200, 80) > 0.9f && At(sources, person, 200, 180) > 0.9f && At(sources, person, 20, 20) < 0.1f);
        Assert.True(At(sources, hair, 200, 80) > 0.9f && At(sources, hair, 200, 200) < 0.1f);
        Assert.True(At(sources, skin, 200, 200) > 0.9f && At(sources, skin, 200, 80) < 0.1f);
    }

    [Fact]
    public void Edges_FollowTheColoursOfThePhoto()
    {
        SkinRetouch.Segmenter = new People();
        using var photo = Photo();
        var sources = new MaskSources(photo);
        sources.Prepare(Set(new PersonComponent()));
        Assert.True(At(sources, new PersonComponent(), 121, 180) > 0.5f);
        Assert.True(At(sources, new PersonComponent(), 116, 180) < 0.5f);
    }

    [Fact]
    public void NoPeople_IsNotFound_AndHasNoCoverage()
    {
        SkinRetouch.Segmenter = new People(0);
        using var photo = Photo();
        var sources = new MaskSources(photo);
        sources.Prepare(Set(new PersonComponent()));
        Assert.Equal(AiStatus.NotFound, sources.Status(new PersonComponent()));
        Assert.Equal(0f, At(sources, new PersonComponent(), 200, 150));
    }

    [Fact]
    public void WithoutAModel_TheMaskDoesNothing()
    {
        SkinRetouch.Segmenter = null;
        SubjectSegmentation.Current = null;
        using var photo = Photo();
        using var before = photo.Clone();
        var set = Set(new SubjectComponent());
        var sources = new MaskSources(photo);
        Assert.False(sources.Prepare(set));
        Assert.Equal(AiStatus.Unavailable, sources.Status(set.Items[0].Components[0]));
        MaskRenderer.Apply(photo, set, GeometryMap.Identity(W, H), sources);
        Assert.Equal(before[200, 150], photo[200, 150]);
    }

    [Fact]
    public void Area_IsZeroOutside_AndKeptPerRectangle()
    {
        var model = new Object();
        SubjectSegmentation.Current = model;
        using var photo = Photo();
        var sources = new MaskSources(photo);
        var area = new AreaComponent { Left = 0.2f, Top = 0.1f, Right = 0.8f, Bottom = 0.9f };
        sources.Prepare(Set(area));
        sources.Prepare(Set(area with { Invert = true }));
        Assert.Equal(1, model.Runs);
        Assert.True(At(sources, area, 200, 150) > 0.9f);
        Assert.Equal(0f, At(sources, area, 40, 150));
        Assert.Equal(0f, At(sources, area, 200, 10));
        sources.Prepare(Set(area with { Right = 0.9f }));
        Assert.Equal(2, model.Runs);
    }

    [Fact]
    public void Develop_PreparesMapsItself_AndAgreesWithThePreviewSources()
    {
        SkinRetouch.Segmenter = new People();
        var set = Set(new PersonComponent());
        using var developed = PhotoPipeline.Develop(Photo(), new PhotoAdjust { Quarter = 1 }, null, masks: set);
        using var photo = Photo();
        var sources = new MaskSources(photo);
        sources.Prepare(set);
        var adjust = new PhotoAdjust { Quarter = 1 };
        using var preview = adjust.Render(photo);
        MaskRenderer.Apply(preview, set, GeometryMap.For(adjust, W, H), sources);
        for (int y = 0; y < preview.Height; y += 5)
        for (int x = 0; x < preview.Width; x += 5)
            Assert.Equal(preview[x, y], developed[x, y]);
        Assert.NotEqual(new Rgb24(40, 90, 160), developed[150, 200]);
    }

    [Fact]
    public void BundledSegmenter_GivesEveryClass()
    {
        using var sky = new Image<Rgb24>(400, 300, new Rgb24(90, 140, 220));
        var mask = new PhSpectre.Skin.OnnxSkinSegmenter().Segment(sky)!;
        var classes = mask.Classes!;
        Assert.Equal(SegmentationResult.Classes, classes.Probabilities.Count);
        for (int i = 0; i < 256 * 256; i += 977)
            Assert.InRange(classes.Probabilities.Sum(p => p[i]), 0.999f, 1.001f);
    }
}
