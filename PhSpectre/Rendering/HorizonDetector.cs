using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Rendering;

public static class HorizonDetector
{
    private const int WorkSide = 640;
    private const float BinDegrees = 0.25f;
    private const int Bins = (int)(90f / BinDegrees);
    private const int Spread = (int)(2f / BinDegrees);
    private const float MinShare = 0.08f;
    private const float MinContrast = 2.5f;
    private const float Level = 0.1f;

    public static float? Detect(Image<Rgb24> source, float maxDegrees)
    {
        ArgumentNullException.ThrowIfNull(source);
        var (width, height, luma) = Luminance(source);
        if (width < 8 || height < 8) return null;

        var magnitude = new float[width * height];
        var angle = new float[width * height];
        double sum = 0;
        for (int y = 1; y < height - 1; y++)
        for (int x = 1; x < width - 1; x++)
        {
            int i = y * width + x;
            float gx = 3 * (luma[i - width + 1] + luma[i + width + 1] - luma[i - width - 1] - luma[i + width - 1]) + 10 * (luma[i + 1] - luma[i - 1]);
            float gy = 3 * (luma[i + width - 1] + luma[i + width + 1] - luma[i - width - 1] - luma[i - width + 1]) + 10 * (luma[i + width] - luma[i - width]);
            float m = MathF.Sqrt(gx * gx + gy * gy);
            magnitude[i] = m;
            angle[i] = MathF.Atan2(gy, gx) * (180f / MathF.PI);
            sum += m;
        }
        float floor = (float)(sum / magnitude.Length) * 1.5f;

        var raw = new double[Bins];
        var moment = new double[Bins];
        for (int i = 0; i < magnitude.Length; i++)
        {
            if (magnitude[i] <= floor) continue;
            float folded = angle[i] - 90f * MathF.Round(angle[i] / 90f);
            int bin = Math.Clamp((int)((folded + 45f) / BinDegrees), 0, Bins - 1);
            double weight = magnitude[i] * magnitude[i];
            raw[bin] += weight;
            moment[bin] += weight * folded;
        }
        double total = raw.Sum();
        if (total <= 0) return null;

        var smooth = Smooth(raw);
        int peak = Array.IndexOf(smooth, smooth.Max());
        if (MathF.Abs(Center(peak)) > maxDegrees) return null;
        if (smooth[peak] < MinContrast * smooth.Average()) return null;

        double near = 0, weighted = 0;
        for (int k = -Spread; k <= Spread; k++)
        {
            int bin = (peak + k + Bins) % Bins;
            near += raw[bin];
            weighted += moment[bin];
        }
        if (near < MinShare * total) return null;

        float tilt = (float)(weighted / near);
        return MathF.Abs(tilt) < Level ? 0f : -tilt;
    }

    private static float Center(int bin) => -45f + (bin + 0.5f) * BinDegrees;

    private static double[] Smooth(double[] raw)
    {
        const int radius = 8;
        var kernel = Enumerable.Range(-radius, 2 * radius + 1).Select(k => Math.Exp(-0.5 * k * k / 16.0)).ToArray();
        var result = new double[Bins];
        for (int i = 0; i < Bins; i++)
            for (int k = -radius; k <= radius; k++)
                result[i] += raw[(i + k + Bins) % Bins] * kernel[k + radius];
        return result;
    }

    private static (int Width, int Height, float[] Luma) Luminance(Image<Rgb24> source)
    {
        int longSide = Math.Max(source.Width, source.Height);
        using var small = longSide > WorkSide
            ? source.Clone(x => x.Resize(Math.Max(1, source.Width * WorkSide / longSide), Math.Max(1, source.Height * WorkSide / longSide)))
            : source.Clone();
        small.Mutate(x => x.GaussianBlur(1.2f));
        var luma = new float[small.Width * small.Height];
        small.ProcessPixelRows(rows =>
        {
            for (int y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++) luma[y * small.Width + x] = 0.299f * row[x].R + 0.587f * row[x].G + 0.114f * row[x].B;
            }
        });
        return (small.Width, small.Height, luma);
    }
}
