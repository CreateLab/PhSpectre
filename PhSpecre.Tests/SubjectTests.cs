using PhSpectre.Subject;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Xunit;

namespace PhSpecre.Tests;

public class SubjectTests
{
    [Fact]
    public void MissingModel_GivesNull_WithoutThrowing()
    {
        Exception? failure = null;
        var segmenter = new OnnxSubjectSegmenter(ex => failure = ex, () => null);
        using var photo = new Image<Rgb24>(100, 80);
        Assert.Null(segmenter.Segment(photo));
        Assert.Null(segmenter.Segment(photo));
        Assert.NotNull(failure);
    }

    [Fact]
    public void BrokenModel_GivesNull_WithoutThrowing()
    {
        var segmenter = new OnnxSubjectSegmenter(model: () => [1, 2, 3]);
        using var photo = new Image<Rgb24>(100, 80);
        Assert.Null(segmenter.Segment(photo));
    }

    [Fact]
    public void BundledModel_FindsAnObjectOnAPlainGround()
    {
        Exception? failure = null;
        var segmenter = new OnnxSubjectSegmenter(ex => failure = ex);
        using var photo = new Image<Rgb24>(640, 480, new Rgb24(225, 222, 215));
        photo.Mutate(x => x.Fill(Color.ParseHex("B02818"), new SixLabors.ImageSharp.Drawing.EllipsePolygon(320, 240, 130)));
        var map = segmenter.Segment(photo);
        Assert.Null(failure);
        Assert.NotNull(map);
        Assert.Equal((320, 320), (map!.Width, map.Height));
        Assert.True(map.Values[160 * 320 + 160] > 0.8f);
        Assert.True(map.Values[10 * 320 + 10] < 0.2f);
    }

    [Fact]
    public void WeakAnswers_MeanNoSubject()
    {
        Assert.All(OnnxSubjectSegmenter.Stretch([0.01f, 0.2f, 0.45f]), v => Assert.Equal(0f, v));
        Assert.Equal([0f, 0.5f, 1f], OnnxSubjectSegmenter.Stretch([0.2f, 0.5f, 0.8f]));
    }
}
