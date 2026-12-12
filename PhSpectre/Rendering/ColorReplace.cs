using System.Text.Json.Serialization;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

public sealed record ColorReplace
{
    public const float MinWidth = 5f, MaxWidth = 90f;
    private const float MinEdge = 3f;

    public float Center { get; init; }
    public float Width { get; init; } = 30f;
    public float Softness { get; init; } = 50f;
    public float Hue { get; init; }
    public float Saturation { get; init; }
    public float Luminance { get; init; }

    [JsonIgnore] public bool IsNeutral => Hue == 0f && Saturation == 0f && Luminance == 0f;

    public static ColorReplace? Normalize(ColorReplace? value)
    {
        if (value == null) return null;
        var clean = value with
        {
            Center = Wrap(Finite(value.Center)),
            Width = Math.Clamp(Finite(value.Width, 30f), MinWidth, MaxWidth),
            Softness = Math.Clamp(Finite(value.Softness, 50f), 0f, 100f),
            Hue = Math.Clamp(Finite(value.Hue), -180f, 180f),
            Saturation = Math.Clamp(Finite(value.Saturation), -100f, 100f),
            Luminance = Math.Clamp(Finite(value.Luminance), -100f, 100f),
        };
        return clean == new ColorReplace() ? null : clean;
    }

    public static float Wrap(float degrees) => ((degrees % 360f) + 360f) % 360f;
    private static float Finite(float v, float fallback = 0f) => float.IsFinite(v) ? v : fallback;

    public void Apply(Image<Rgb24> image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (IsNeutral) return;
        var plan = new Plan(this);
        Parallel.For(0, image.Height, y =>
        {
            var row = image.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < row.Length; x++) row[x] = plan.Pixel(row[x]);
        });
    }

    private readonly struct Plan(ColorReplace c)
    {
        private readonly float _center = Wrap(c.Center), _width = c.Width,
            _inner = MathF.Min(c.Width * (1f - c.Softness / 100f * 0.95f), c.Width - MinEdge);
        private readonly float _hue = c.Hue, _sat = c.Saturation / 100f, _lum = c.Luminance / 100f;

        public Rgb24 Pixel(Rgb24 p)
        {
            float r = p.R / 255f, g = p.G / 255f, b = p.B / 255f;
            float max = MathF.Max(r, MathF.Max(g, b)), min = MathF.Min(r, MathF.Min(g, b)), chroma = max - min;
            if (chroma < 0.03f) return p;

            float h = Hue(r, g, b, max, chroma);
            float d = MathF.Abs(h - _center);
            if (d > 180f) d = 360f - d;
            float weight = (1f - ToneMath.Smooth(_inner, _width, d)) * ToneMath.Smooth(0.03f, 0.2f, chroma);
            if (!(weight > 0f)) return p;

            float s = chroma / max, v = max;
            h = Wrap(h + _hue);
            s = Math.Clamp(s * (1f + _sat), 0f, 1f);
            v = _lum >= 0f ? v + (1f - v) * _lum : v * (1f + _lum);
            var changed = FromHsv(h, s, Math.Clamp(v, 0f, 1f));
            // Blend the colours, not the hue angle: a partly selected pixel must not pass through the hues in between.
            return new Rgb24(ToneMath.Lerp(p.R, changed.R, weight), ToneMath.Lerp(p.G, changed.G, weight), ToneMath.Lerp(p.B, changed.B, weight));
        }

        private static float Hue(float r, float g, float b, float max, float chroma)
        {
            float h = max == r ? (g - b) / chroma % 6f : max == g ? (b - r) / chroma + 2f : (r - g) / chroma + 4f;
            return Wrap(h * 60f);
        }

        private static Rgb24 FromHsv(float h, float s, float v)
        {
            float c = v * s, hp = h / 60f, x = c * (1f - MathF.Abs(hp % 2f - 1f)), m = v - c;
            var (r, g, b) = (int)hp switch
            {
                0 => (c, x, 0f), 1 => (x, c, 0f), 2 => (0f, c, x), 3 => (0f, x, c), 4 => (x, 0f, c), _ => (c, 0f, x),
            };
            return new Rgb24(ToneMath.ToByte(r + m), ToneMath.ToByte(g + m), ToneMath.ToByte(b + m));
        }
    }
}
