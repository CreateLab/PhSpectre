using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

public sealed class HueSpectrum
{
    public const int Bins = 72;
    private const int MaxSamples = 250_000;
    private const float MinChroma = 0.05f;

    private readonly float[] _weight = new float[Bins];

    private HueSpectrum() { }

    public IReadOnlyList<float> Weight => _weight;
    public float Neutral { get; private set; }
    public bool IsEmpty => _weight.All(w => w <= 0f);

    public static float BinCenter(int bin) => (bin + 0.5f) * (360f / Bins);

    public static HueSpectrum Compute(Image<Rgb24> image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var spectrum = new HueSpectrum();
        int step = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((double)image.Width * image.Height / MaxSamples)));
        long total = 0, gray = 0;
        var sums = new double[Bins];
        for (int y = step / 2; y < image.Height; y += step)
        {
            var row = image.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            for (int x = step / 2; x < row.Length; x += step)
            {
                var p = row[x];
                float r = p.R / 255f, g = p.G / 255f, b = p.B / 255f;
                float max = MathF.Max(r, MathF.Max(g, b)), chroma = max - MathF.Min(r, MathF.Min(g, b));
                total++;
                if (chroma < MinChroma) { gray++; continue; }
                float h = max == r ? (g - b) / chroma % 6f : max == g ? (b - r) / chroma + 2f : (r - g) / chroma + 4f;
                int bin = Math.Clamp((int)(ColorReplace.Wrap(h * 60f) / (360f / Bins)), 0, Bins - 1);
                sums[bin] += Math.Min(1f, chroma * 2f);
            }
        }
        if (total == 0) return spectrum;
        for (int i = 0; i < Bins; i++) spectrum._weight[i] = (float)(sums[i] / total);
        spectrum.Neutral = (float)gray / total;
        return spectrum;
    }
}
