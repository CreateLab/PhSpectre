using System.Numerics;
using System.Text.Json.Serialization;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

public sealed record ColorGrade
{
    private const float Strength = 0.35f;

    public float ShadowHue { get; init; }
    public float ShadowAmount { get; init; }
    public float MidHue { get; init; }
    public float MidAmount { get; init; }
    public float HighHue { get; init; }
    public float HighAmount { get; init; }
    public float Balance { get; init; }

    [JsonIgnore] public bool IsNeutral => ShadowAmount == 0f && MidAmount == 0f && HighAmount == 0f;

    public static ColorGrade? Normalize(ColorGrade? value)
    {
        if (value == null) return null;
        var clean = value with
        {
            ShadowHue = Wrap(Finite(value.ShadowHue)), MidHue = Wrap(Finite(value.MidHue)), HighHue = Wrap(Finite(value.HighHue)),
            ShadowAmount = Math.Clamp(Finite(value.ShadowAmount), 0f, 100f),
            MidAmount = Math.Clamp(Finite(value.MidAmount), 0f, 100f),
            HighAmount = Math.Clamp(Finite(value.HighAmount), 0f, 100f),
            Balance = Math.Clamp(Finite(value.Balance), -100f, 100f),
        };
        return clean.IsNeutral ? null : clean;
    }

    private static float Wrap(float degrees) => ((degrees % 360f) + 360f) % 360f;
    private static float Finite(float v) => float.IsFinite(v) ? v : 0f;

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

    private readonly struct Plan
    {
        private readonly Vector3 _shadow, _mid, _high;
        private readonly float _low, _high0;

        public Plan(ColorGrade g)
        {
            _shadow = Offset(g.ShadowHue, g.ShadowAmount);
            _mid = Offset(g.MidHue, g.MidAmount);
            _high = Offset(g.HighHue, g.HighAmount);
            float shift = g.Balance / 100f * 0.25f;
            _low = shift;
            _high0 = shift;
        }

        private static Vector3 Offset(float hue, float amount)
        {
            if (amount <= 0f) return Vector3.Zero;
            var tint = Hsv(hue);
            float mean = (tint.X + tint.Y + tint.Z) / 3f;
            return (tint - new Vector3(mean)) * (amount / 100f * Strength);
        }

        private static Vector3 Hsv(float h)
        {
            float hp = h / 60f, x = 1f - MathF.Abs(hp % 2f - 1f);
            return (int)hp switch
            {
                0 => new Vector3(1, x, 0), 1 => new Vector3(x, 1, 0), 2 => new Vector3(0, 1, x),
                3 => new Vector3(0, x, 1), 4 => new Vector3(x, 0, 1), _ => new Vector3(1, 0, x),
            };
        }

        public Rgb24 Pixel(Rgb24 p)
        {
            var c = new Vector3(p.R, p.G, p.B) / 255f;
            float luma = ToneMath.Luma(c);
            float ws = 1f - ToneMath.Smooth(0.1f + _low, 0.5f + _low, luma);
            float wh = ToneMath.Smooth(0.5f + _high0, 0.9f + _high0, luma);
            float wm = MathF.Max(0f, 1f - ws - wh);
            c += _shadow * ws + _mid * wm + _high * wh;
            return new Rgb24(ToneMath.ToByte(c.X), ToneMath.ToByte(c.Y), ToneMath.ToByte(c.Z));
        }
    }
}
