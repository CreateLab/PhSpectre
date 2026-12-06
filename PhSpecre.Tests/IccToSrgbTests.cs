using System.Buffers.Binary;
using System.Text;
using PhSpectre.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PhSpecre.Tests;

public class IccToSrgbTests
{
    private static byte[] Profile((float X, float Y, float Z) r, (float X, float Y, float Z) g, (float X, float Y, float Z) b)
    {
        var tags = new List<(string Sig, byte[] Data)>();
        foreach (var (sig, c) in new[] { ("rXYZ", r), ("gXYZ", g), ("bXYZ", b) }) tags.Add((sig, Xyz(c)));
        var para = Para(2.4f, 1 / 1.055f, 0.055f / 1.055f, 1 / 12.92f, 0.04045f);
        foreach (var sig in new[] { "rTRC", "gTRC", "bTRC" }) tags.Add((sig, para));

        int offset = 132 + tags.Count * 12;
        var table = new List<byte>();
        var body = new List<byte>();
        foreach (var (sig, data) in tags)
        {
            table.AddRange(Encoding.ASCII.GetBytes(sig));
            table.AddRange(Be((uint)(offset + body.Count)));
            table.AddRange(Be((uint)data.Length));
            body.AddRange(data);
        }
        var file = new byte[128];
        Encoding.ASCII.GetBytes("RGB ").CopyTo(file, 16);
        return [.. file, .. Be((uint)tags.Count), .. table, .. body];
    }

    private static byte[] Be(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); return b; }
    private static byte[] S15(float v) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, (int)MathF.Round(v * 65536f)); return b; }

    private static byte[] Xyz((float X, float Y, float Z) c) =>
        [.. Encoding.ASCII.GetBytes("XYZ "), 0, 0, 0, 0, .. S15(c.X), .. S15(c.Y), .. S15(c.Z)];

    private static byte[] Para(params float[] p) =>
        [.. Encoding.ASCII.GetBytes("para"), 0, 0, 0, 0, 0, 3, 0, 0, .. p.SelectMany(S15)];

    private static byte[] DisplayP3() =>
        Profile((0.5151f, 0.2412f, -0.0011f), (0.2920f, 0.6922f, 0.0419f), (0.1571f, 0.0666f, 0.7841f));

    private static byte[] Srgb() =>
        Profile((0.4360747f, 0.2225045f, 0.0139322f), (0.3850649f, 0.7168786f, 0.0971045f), (0.1430804f, 0.0606169f, 0.7141733f));

    [Fact]
    public void Display_P3_colours_are_converted_and_greys_stay_grey()
    {
        using var img = new Image<Rgb24>(2, 1);
        img[0, 0] = new Rgb24(128, 128, 128);
        img[1, 0] = new Rgb24(200, 120, 60);
        Assert.True(IccToSrgb.TryConvert(img, DisplayP3()));
        Assert.InRange(img[0, 0].R, 126, 130);
        Assert.InRange(img[0, 0].G, 126, 130);
        Assert.InRange(img[0, 0].B, 126, 130);
        Assert.True(img[1, 0].R > 200 && img[1, 0].B < 60, $"P3 colour was not widened into sRGB: {img[1, 0]}");
    }

    [Fact]
    public void An_srgb_profile_is_left_alone()
    {
        using var img = new Image<Rgb24>(1, 1, new Rgb24(200, 120, 60));
        Assert.False(IccToSrgb.TryConvert(img, Srgb()));
        Assert.Equal(new Rgb24(200, 120, 60), img[0, 0]);
    }

    [Fact]
    public void A_broken_profile_is_ignored()
    {
        using var img = new Image<Rgb24>(1, 1, new Rgb24(200, 120, 60));
        Assert.False(IccToSrgb.TryConvert(img, new byte[40]));
        Assert.Equal(new Rgb24(200, 120, 60), img[0, 0]);
    }
}
