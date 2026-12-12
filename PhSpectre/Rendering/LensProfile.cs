using System.Text.Json.Serialization;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

// R1..R4 and V1..V3 are in units of the half diagonal (the corner is 1), so a profile does not depend on the resolution.
public sealed record LensProfile(string Name, double R1, double R2, double R3, double R4, double V1, double V2, double V3)
{
    private const int Steps = 512;
    private const double MaxTerm = 8, MinFalloff = 0.3, MinGain = 0.5, MaxGain = 3, EncodingGamma = 2.2, Reach = 1.2;

    [JsonIgnore] public bool Distorts => R1 != 0 || R2 != 0 || R3 != 0 || R4 != 0;
    [JsonIgnore] public bool Vignettes => V1 != 0 || V2 != 0 || V3 != 0;

    internal LensProfile? Normalized()
    {
        double[] terms = [R1, R2, R3, R4, V1, V2, V3];
        if (terms.Any(t => !double.IsFinite(t) || Math.Abs(t) > MaxTerm) || (!Distorts && !Vignettes)) return null;
        var safe = (Distorts && Folds() ? this with { R1 = 0, R2 = 0, R3 = 0, R4 = 0 } : this) with { Name = Name?.Trim() ?? "" };
        return safe.Distorts || safe.Vignettes ? safe : null;
    }

    internal double Radial(double r) => 1 + r * (R1 + r * (R2 + r * (R3 + r * R4)));

    // A corrected radius that stops growing, or turns negative, would fold the picture over itself.
    private bool Folds()
    {
        double last = 0;
        for (int i = 1; i <= Steps; i++)
        {
            double r = Reach * i / Steps, mapped = r * Radial(r);
            if (!(mapped > last)) return true;
            last = mapped;
        }
        return false;
    }

    public void Brighten(Image<Rgb24> img, int originX, int originY, int fullW, int fullH)
    {
        if (!Vignettes || fullW < 1 || fullH < 1) return;
        var gain = new float[Steps + 2];
        for (int i = 0; i < gain.Length; i++)
        {
            double r2 = (double)i / Steps, falloff = 1 + r2 * (V1 + r2 * (V2 + r2 * V3));
            // The picture is stored gamma-encoded: a linear-light gain is the same gain raised to 1/gamma there.
            gain[i] = (float)Math.Clamp(Math.Pow(1 / Math.Max(falloff, MinFalloff), 1 / EncodingGamma), MinGain, MaxGain);
        }
        double cx = fullW / 2.0, cy = fullH / 2.0, inv = 1 / (cx * cx + cy * cy);
        Parallel.For(0, img.Height, y =>
        {
            var row = img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            double dy = originY + y + 0.5 - cy;
            for (int x = 0; x < row.Length; x++)
            {
                double dx = originX + x + 0.5 - cx;
                double t = Math.Min((dx * dx + dy * dy) * inv, 1) * Steps;
                int i = (int)t;
                float g = gain[i] + (gain[i + 1] - gain[i]) * (float)(t - i);
                var p = row[x];
                row[x] = new Rgb24(Scale(p.R, g), Scale(p.G, g), Scale(p.B, g));
            }
        });
    }

    private static byte Scale(byte v, float g) => (byte)Math.Min(v * g + 0.5f, 255f);
}
