using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class WatermarkTests
{
    private static int Changed(Image<Rgb24> img, Rectangle area)
    {
        int n = 0;
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
                if (img[x, y] != new Rgb24(40, 40, 40)) n++;
        return n;
    }

    private static Image<Rgb24> Flat() => new(600, 400, new Rgb24(40, 40, 40));

    [Fact]
    public void Empty_text_changes_nothing()
    {
        using var img = Flat();
        WatermarkRenderer.Apply(img, new WatermarkStyle(" "));
        Assert.Equal(0, Changed(img, new Rectangle(0, 0, 600, 400)));
    }

    [Theory]
    [InlineData(WatermarkCorner.BottomRight, 300, 200, 300, 200)]
    [InlineData(WatermarkCorner.TopLeft, 0, 0, 300, 200)]
    public void Text_lands_in_its_corner_only(WatermarkCorner corner, int x, int y, int w, int h)
    {
        using var img = Flat();
        WatermarkRenderer.Apply(img, new WatermarkStyle("© Test", corner, 6, 100));
        var inside = new Rectangle(x, y, w, h);
        Assert.True(Changed(img, inside) > 20);
        var opposite = corner == WatermarkCorner.TopLeft ? new Rectangle(300, 200, 300, 200) : new Rectangle(0, 0, 300, 200);
        Assert.Equal(0, Changed(img, opposite));
    }
}
