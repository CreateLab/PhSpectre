using System.Numerics;

namespace PhSpectre.Rendering;

internal static partial class ToneMath
{
    public static readonly float[] Decode = BuildDecode();
    private static readonly float[] EncodeTable = BuildEncode();
    private const int EncodeSize = 4096;

    private static float[] BuildDecode()
    {
        var t = new float[256];
        for (int i = 0; i < 256; i++) t[i] = SrgbToLinear(i / 255f);
        return t;
    }

    private static float[] BuildEncode()
    {
        var t = new float[EncodeSize];
        for (int i = 0; i < EncodeSize; i++) t[i] = LinearToSrgb(i / (float)(EncodeSize - 1));
        return t;
    }

    public static float SrgbToLinear(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
    public static float LinearToSrgb(float v) => v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1f / 2.4f) - 0.055f;

    public static float Encode(float linear)
    {
        float at = Math.Clamp(linear, 0f, 1f) * (EncodeSize - 1);
        int i = Math.Min((int)at, EncodeSize - 2);
        return EncodeTable[i] + (EncodeTable[i + 1] - EncodeTable[i]) * (at - i);
    }

    private const float ShoulderKnee = 0.9f;

    // A gain pushes values past white: roll them off towards it instead of clipping, so highlights keep their steps.
    public static float Shoulder(float linear, float gain)
    {
        if (gain <= 1f || linear <= ShoulderKnee) return linear;
        float over = linear - ShoulderKnee;
        float bend = 1f / (1f - ShoulderKnee) - 1f / (gain - ShoulderKnee);
        return ShoulderKnee + over / (1f + over * bend);
    }

    public static float Unshoulder(float linear, float gain)
    {
        if (gain <= 1f || linear <= ShoulderKnee) return linear;
        float bent = linear - ShoulderKnee;
        float bend = 1f / (1f - ShoulderKnee) - 1f / (gain - ShoulderKnee);
        return ShoulderKnee + bent / (1f - bent * bend);
    }

    public static float[] GainTable(Vector3 gain, LevelPoints? points = null)
    {
        var t = new float[768];
        for (int i = 0; i < 256; i++)
        {
            t[i] = Gained(i, 0, gain.X);
            t[256 + i] = Gained(i, 1, gain.Y);
            t[512 + i] = Gained(i, 2, gain.Z);
        }
        return t;

        float Gained(int v, int channel, float g)
        {
            float linear = points == null ? Decode[v] : SrgbToLinear(points.Map(v / 255f, channel));
            return Math.Clamp(LinearToSrgb(Math.Clamp(Shoulder(linear * g, g), 0f, 1f)), 0f, 1f);
        }
    }

    public static float Luma(Vector3 c) => 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;

    public static float Smooth(float e0, float e1, float x)
    {
        if (e1 <= e0) return x < e0 ? 0f : 1f;
        float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public static Vector3 WhiteBalanceGain(float temperature, float tint)
    {
        if (temperature == 0f && tint == 0f) return Vector3.One;
        float warmth = temperature / 100f * 0.6f, t = tint / 100f * 0.3f;
        const float k = 0.5f;
        var g = new Vector3(MathF.Pow(2f, warmth * k), MathF.Pow(2f, -t), MathF.Pow(2f, -warmth * k));
        return g / Luma(g);
    }

    public static Vector3 Tone(Vector3 c, float contrast, float highlights, float shadows, float whites, float blacks)
    {
        float l = Math.Clamp(Luma(c), 0f, 1f);
        float n = Upper(l, highlights, 0.45f, 0.35f, 0.7f);
        n = 1f - Upper(1f - n, -shadows, 0.45f, 0.35f, 0.7f);
        n = Upper(n, whites, 0.6f, 0.2f, 0.5f);
        n = 1f - Upper(1f - n, -blacks, 0.6f, 0.2f, 0.5f);
        if (contrast > 0) n += (Smooth(0f, 1f, n) - n) * contrast;
        else if (contrast < 0) n = 0.5f + (n - 0.5f) * (1f + contrast * 0.5f);
        n = Math.Clamp(n, 0f, 1f);
        var scaled = c * MathF.Min(n / MathF.Max(l, 1e-4f), 4f);
        float top = MathF.Max(scaled.X, MathF.Max(scaled.Y, scaled.Z));
        return top <= 1f ? scaled : scaled + (new Vector3(n) - scaled) * ((top - 1f) / (top - n));
    }

    private static float Upper(float x, float amt, float edge, float gain, float floor)
    {
        if (amt == 0f) return x;
        if (amt > 0f) return x + amt * gain * Smooth(edge, 1f, x) * (1f - x);
        float t = Math.Clamp((x - edge) / (1f - edge), 0f, 1f);
        return x + amt * floor * (1f - edge) * (t * t * t - t * t * t * t * 0.5f);
    }

    public static Vector3 VibranceSaturation(Vector3 c, float saturation, float vibrance)
    {
        float gray = Luma(c);
        float chroma = MathF.Max(c.X, MathF.Max(c.Y, c.Z)) - MathF.Min(c.X, MathF.Min(c.Y, c.Z));
        float scale = (1f + saturation) * (1f + vibrance * (1f - Math.Clamp(chroma, 0f, 1f)));
        return new Vector3(gray) + (c - new Vector3(gray)) * MathF.Max(scale, 0f);
    }

    public static float Hash(int x, int y)
    {
        uint h = (uint)x * 374761393u + (uint)y * 668265263u;
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return (h & 0xFFFFFF) / (float)0x1000000;
    }

    public static byte Lerp(byte from, byte to, float t) => (byte)(from + (to - from) * t + 0.5f);

    public static byte ToByte(float v) => v <= 0f ? (byte)0 : v >= 1f ? (byte)255 : (byte)(v * 255f + 0.5f);
}
