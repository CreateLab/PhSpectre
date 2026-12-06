using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Rendering;

internal static class Fringe
{
    private const float MinSigma = 1.5f, LongSideShare = 700f;
    private const float PurpleFrom = 245f, PurpleTo = 330f, GreenFrom = 70f, GreenTo = 170f;

    internal static float Sigma(int photoLongSide) => Math.Max(MinSigma, photoLongSide / LongSideShare);

    public static void Remove(Image<Rgb24> img, float amount, int photoLongSide)
    {
        int w = img.Width, h = img.Height;
        using var near = Nearness(img, w, h, Sigma(photoLongSide));
        Parallel.For(0, h, y =>
        {
            var row = img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            var edge = near.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < w; x++) row[x] = Pixel(row[x], edge[x].PackedValue / 255f, amount);
        });
    }

    // How close each pixel is to a strong brightness edge: the gradient, spread out by a blur.
    private static Image<L8> Nearness(Image<Rgb24> img, int w, int h, float sigma)
    {
        var luma = new float[w * h];
        Parallel.For(0, h, y =>
        {
            var row = img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < w; x++) luma[y * w + x] = (0.2126f * row[x].R + 0.7152f * row[x].G + 0.0722f * row[x].B) / 255f;
        });
        var gradient = new Image<L8>(w, h);
        Parallel.For(0, h, y =>
        {
            var row = gradient.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            int up = Math.Max(0, y - 1), down = Math.Min(h - 1, y + 1);
            for (int x = 0; x < w; x++)
            {
                int left = Math.Max(0, x - 1), right = Math.Min(w - 1, x + 1);
                float g = MathF.Abs(luma[y * w + right] - luma[y * w + left]) + MathF.Abs(luma[down * w + x] - luma[up * w + x]);
                row[x] = new L8((byte)Math.Clamp((int)(g * 255f), 0, 255));
            }
        });
        gradient.Mutate(c => c.GaussianBlur(sigma));
        return gradient;
    }

    private static Rgb24 Pixel(Rgb24 p, float nearEdge, float amount)
    {
        float edge = ToneMath.Smooth(0.06f, 0.3f, nearEdge);
        if (edge <= 0f) return p;
        float r = p.R / 255f, g = p.G / 255f, b = p.B / 255f;
        float max = MathF.Max(r, MathF.Max(g, b)), min = MathF.Min(r, MathF.Min(g, b)), chroma = max - min;
        if (chroma < 0.12f) return p;

        float hue = max == r ? (g - b) / chroma % 6f : max == g ? (b - r) / chroma + 2f : (r - g) / chroma + 4f;
        hue = ((hue * 60f) % 360f + 360f) % 360f;
        float band = MathF.Max(Band(hue, PurpleFrom, PurpleTo), Band(hue, GreenFrom, GreenTo));
        float weight = amount * edge * band * ToneMath.Smooth(0.12f, 0.35f, chroma);
        if (weight <= 0f) return p;
        float luma = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        return new Rgb24(ToneMath.ToByte(r + (luma - r) * weight), ToneMath.ToByte(g + (luma - g) * weight), ToneMath.ToByte(b + (luma - b) * weight));
    }

    private static float Band(float hue, float from, float to)
    {
        float edge = (to - from) * 0.25f;
        return ToneMath.Smooth(from, from + edge, hue) * (1f - ToneMath.Smooth(to - edge, to, hue));
    }
}
