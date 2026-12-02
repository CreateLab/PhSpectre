using System.Numerics;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

// Mirrors Tone and VibranceSaturation in ToneMath.cs line by line.
internal static partial class ToneMath
{
    public readonly record struct ToneSettings(Vector3 Gain, bool Linear, bool Light, bool Colour,
        float Contrast, float Highlights, float Shadows, float Whites, float Blacks, float Saturation, float Vibrance,
        bool Portable = false);

    public static void ToneRow(Span<Rgb24> row, in ToneSettings s)
    {
        int done = Vector.IsHardwareAccelerated && !s.Portable ? ToneVectors(row, s) : 0;
        var decode = Decode;
        for (int x = done; x < row.Length; x++)
        {
            ref var px = ref row[x];
            Vector3 c;
            if (s.Linear)
            {
                var l = new Vector3(decode[px.R], decode[px.G], decode[px.B]) * s.Gain;
                c = new Vector3(Encode(l.X), Encode(l.Y), Encode(l.Z));
            }
            else c = new Vector3(px.R, px.G, px.B) / 255f;
            if (s.Light) c = Tone(c, s.Contrast, s.Highlights, s.Shadows, s.Whites, s.Blacks);
            if (s.Colour) c = VibranceSaturation(c, s.Saturation, s.Vibrance);
            px = new Rgb24(ToByte(c.X), ToByte(c.Y), ToByte(c.Z));
        }
    }

    private static int ToneVectors(Span<Rgb24> row, in ToneSettings s)
    {
        int n = Vector<float>.Count;
        var decode = Decode;
        Span<float> red = stackalloc float[n], green = stackalloc float[n], blue = stackalloc float[n];
        var one = Vector<float>.One;
        var zero = Vector<float>.Zero;
        var lumaR = new Vector<float>(0.2126f);
        var lumaG = new Vector<float>(0.7152f);
        var lumaB = new Vector<float>(0.0722f);

        int x = 0;
        for (; x <= row.Length - n; x += n)
        {
            for (int i = 0; i < n; i++)
            {
                var p = row[x + i];
                if (s.Linear)
                {
                    red[i] = Encode(decode[p.R] * s.Gain.X);
                    green[i] = Encode(decode[p.G] * s.Gain.Y);
                    blue[i] = Encode(decode[p.B] * s.Gain.Z);
                }
                else
                {
                    red[i] = p.R / 255f; green[i] = p.G / 255f; blue[i] = p.B / 255f;
                }
            }
            var r = new Vector<float>(red);
            var g = new Vector<float>(green);
            var b = new Vector<float>(blue);

            if (s.Light)
            {
                var l = Vector.Min(Vector.Max(r * lumaR + g * lumaG + b * lumaB, zero), one);
                var v = Upper(l, s.Highlights, 0.45f, 0.35f, 0.7f);
                v = one - Upper(one - v, -s.Shadows, 0.45f, 0.35f, 0.7f);
                v = Upper(v, s.Whites, 0.6f, 0.2f, 0.5f);
                v = one - Upper(one - v, -s.Blacks, 0.6f, 0.2f, 0.5f);
                if (s.Contrast > 0) v += (Smooth(0f, 1f, v) - v) * s.Contrast;
                else if (s.Contrast < 0) v = new Vector<float>(0.5f) + (v - new Vector<float>(0.5f)) * (1f + s.Contrast * 0.5f);
                v = Vector.Min(Vector.Max(v, zero), one);
                var some = Vector.GreaterThan(l, new Vector<float>(1e-4f));
                var k = Vector.Min(v / Vector.Max(l, new Vector<float>(1e-4f)), new Vector<float>(4f));
                var lift = v - l;
                var sr = r * k; var sg = g * k; var sb = b * k;
                var top = Vector.Max(sr, Vector.Max(sg, sb));
                var fit = Vector.ConditionalSelect(Vector.GreaterThan(top, one), (top - one) / (top - v), zero);
                r = Vector.ConditionalSelect(some, sr + (v - sr) * fit, r + lift);
                g = Vector.ConditionalSelect(some, sg + (v - sg) * fit, g + lift);
                b = Vector.ConditionalSelect(some, sb + (v - sb) * fit, b + lift);
            }
            if (s.Colour)
            {
                var gray = r * lumaR + g * lumaG + b * lumaB;
                var chroma = Vector.Max(r, Vector.Max(g, b)) - Vector.Min(r, Vector.Min(g, b));
                var scale = (one + new Vector<float>(s.Vibrance) * (one - Vector.Min(Vector.Max(chroma, zero), one))) * (1f + s.Saturation);
                scale = Vector.Max(scale, zero);
                r = gray + (r - gray) * scale;
                g = gray + (g - gray) * scale;
                b = gray + (b - gray) * scale;
            }

            r.CopyTo(red); g.CopyTo(green); b.CopyTo(blue);
            for (int i = 0; i < n; i++) row[x + i] = new Rgb24(ToByte(red[i]), ToByte(green[i]), ToByte(blue[i]));
        }
        return x;
    }

    private static Vector<float> Smooth(float e0, float e1, Vector<float> x)
    {
        var t = Vector.Min(Vector.Max((x - new Vector<float>(e0)) * (1f / (e1 - e0)), Vector<float>.Zero), Vector<float>.One);
        return t * t * (new Vector<float>(3f) - t * 2f);
    }

    private static Vector<float> Upper(Vector<float> x, float amount, float edge, float gain, float floor)
    {
        if (amount == 0f) return x;
        if (amount > 0f) return x + Smooth(edge, 1f, x) * (amount * gain) * (Vector<float>.One - x);
        var t = Vector.Min(Vector.Max((x - new Vector<float>(edge)) * (1f / (1f - edge)), Vector<float>.Zero), Vector<float>.One);
        var cube = t * t * t;
        return x + (cube - cube * t * 0.5f) * (amount * floor * (1f - edge));
    }
}
