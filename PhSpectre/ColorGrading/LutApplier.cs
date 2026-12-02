using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.ColorGrading;

public static class LutApplier
{
    public static void Apply(Image<Rgb24> image, CubeLut lut, float strength = 1f)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(lut);
        strength = Math.Clamp(strength, 0f, 1f);
        if (strength == 0f) return;

        const float inv = 1f / 255f;

        Parallel.For(0, image.Height, y =>
        {
            var row = image.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < row.Length; x++)
            {
                ref var p = ref row[x];
                float r = p.R * inv, g = p.G * inv, b = p.B * inv;
                var o = lut.Evaluate(r, g, b);

                if (strength < 1f)
                {
                    o.X = r + (o.X - r) * strength;
                    o.Y = g + (o.Y - g) * strength;
                    o.Z = b + (o.Z - b) * strength;
                }

                p.R = Rendering.ToneMath.ToByte(o.X);
                p.G = Rendering.ToneMath.ToByte(o.Y);
                p.B = Rendering.ToneMath.ToByte(o.Z);
            }
        });
    }

}
