using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

// Blurs, darkens or fades everything behind the people in a photo. The edge and the blurred background come from a
// reduced copy of the whole photo, so the preview, a piece at 100% and the export agree, and the cost hardly grows
// with the size of the photo.
public static class BackgroundBlur
{
    // Blur radius at full slider, as a share of the photo's long side.
    private const float MaxShare = 0.025f;
    // Below this slider value the blurred background fades in from the sharp one.
    private const float FadeIn = 8f;
    // With less of the photo covered by people there is nothing to keep sharp, and all of it would blur.
    private const float LeastPeople = 0.02f;
    private const int SmallestBlurSide = 320;

    private static readonly float[] ToLinear = Enumerable.Range(0, 256).Select(i => SrgbToLinear(i / 255f)).ToArray();
    private const int Steps = 4096;
    private static readonly byte[] ToSrgb = Enumerable.Range(0, Steps + 1).Select(i => LinearToSrgb(i / (float)Steps)).ToArray();

    // `blur` is 0..100, `light` and `saturation` -100..100; changes the image in place. For a piece of a photo pass
    // the mask of the whole photo, cut to the piece.
    public static void Apply(Image<Rgb24> image, float blur, float light, float saturation, SkinMask? mask = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        blur = Math.Clamp(blur, 0f, 100f);
        light = Math.Clamp(light, -100f, 100f);
        saturation = Math.Clamp(saturation, -100f, 100f);
        if (blur <= 0f && light == 0f && saturation == 0f) return;
        mask ??= SkinRetouch.Segmenter?.Segment(image);
        if (mask?.Subject is not { } subject || subject.Coverage < LeastPeople) return;

        var edge = subject.Edge;
        var back = blur > 0f ? subject.Blur(blur / 100f * MaxShare) : null;
        float fade = Math.Min(1f, blur / FadeIn);
        float gain = MathF.Pow(2f, light / 100f * 1.5f), colour = 1f + saturation / 100f;

        int w = image.Width, h = image.Height;
        Parallel.For(0, h, y =>
        {
            var row = image.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            double v = mask.Top + (y + 0.5) / h * mask.Down;
            for (int x = 0; x < row.Length; x++)
            {
                double u = mask.Left + (x + 0.5) / w * mask.Across;
                var p = row[x];
                float alpha = edge.Alpha(u, v, p);
                if (alpha >= 0.999f) continue;

                float r = ToLinear[p.R], g = ToLinear[p.G], b = ToLinear[p.B];
                float br = r, bg = g, bb = b;
                if (back != null)
                {
                    back.Sample(u, v, out float sr, out float sg, out float sb);
                    br += (sr - br) * fade; bg += (sg - bg) * fade; bb += (sb - bb) * fade;
                }
                br *= gain; bg *= gain; bb *= gain;
                float luma = 0.2126f * br + 0.7152f * bg + 0.0722f * bb;
                br = luma + (br - luma) * colour; bg = luma + (bg - luma) * colour; bb = luma + (bb - luma) * colour;

                row[x] = new Rgb24(Encode(br + (r - br) * alpha), Encode(bg + (g - bg) * alpha), Encode(bb + (b - bb) * alpha));
            }
        });
    }

    private static byte Encode(float linear) => ToSrgb[(int)(Math.Clamp(linear, 0f, 1f) * Steps + 0.5f)];

    private static float SrgbToLinear(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);

    private static byte LinearToSrgb(float v) =>
        (byte)(255f * (v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1f / 2.4f) - 0.055f) + 0.5f);

    // A small copy of a photo, row after row.
    internal sealed record Reduced(Rgb24[] Pixels, int Width, int Height)
    {
        // Averages up to `samples` x `samples` pixels of every cell: a full resize of a large photo is slow.
        public static Reduced From(int sourceW, int sourceH, int longSide, int samples, Func<int, int, Rgb24> at)
        {
            double scale = Math.Min(1.0, (double)longSide / Math.Max(sourceW, sourceH));
            int w = Math.Max(1, (int)Math.Round(sourceW * scale)), h = Math.Max(1, (int)Math.Round(sourceH * scale));
            var pixels = new Rgb24[w * h];
            Parallel.For(0, h, y =>
            {
                double cellH = (double)sourceH / h, cellW = (double)sourceW / w;
                int down = Math.Clamp((int)Math.Ceiling(cellH), 1, samples), across = Math.Clamp((int)Math.Ceiling(cellW), 1, samples);
                for (int x = 0; x < w; x++)
                {
                    int r = 0, g = 0, b = 0;
                    for (int j = 0; j < down; j++)
                    {
                        int py = Math.Min(sourceH - 1, (int)((y + (j + 0.5) / down) * cellH));
                        for (int i = 0; i < across; i++)
                        {
                            var p = at(Math.Min(sourceW - 1, (int)((x + (i + 0.5) / across) * cellW)), py);
                            r += p.R; g += p.G; b += p.B;
                        }
                    }
                    int n = down * across;
                    pixels[y * w + x] = new Rgb24((byte)((r + n / 2) / n), (byte)((g + n / 2) / n), (byte)((b + n / 2) / n));
                }
            });
            return new Reduced(pixels, w, h);
        }

        public Reduced Shrink(int longSide) =>
            longSide >= Math.Max(Width, Height) ? this : From(Width, Height, longSide, 4, (x, y) => Pixels[y * Width + x]);
    }

    // The people of one photo: what is needed to draw their edge and to blur what is behind them.
    internal sealed class Subject
    {
        private const int CopySide = 1600, EdgeSide = 640;

        private readonly float[] _coarse;
        private readonly int _coarseW, _coarseH;
        private readonly Reduced _copy;
        private readonly Lazy<EdgeModel> _edge;
        private readonly object _gate = new();
        private (float Share, Blurred Result)? _last;

        public float Coverage { get; }
        public EdgeModel Edge => _edge.Value;

        // `person` is the probability of a person on a small grid over the whole photo.
        public Subject(float[] person, int width, int height, Image<Rgb24> photo)
        {
            _coarse = person; _coarseW = width; _coarseH = height;
            float sum = 0f;
            foreach (var v in person) sum += Math.Clamp(v, 0f, 1f);
            Coverage = sum / person.Length;
            var frame = photo.Frames.RootFrame;
            _copy = Reduced.From(photo.Width, photo.Height, CopySide, 3, (x, y) => frame.DangerousGetPixelRowMemory(y).Span[x]);
            _edge = new Lazy<EdgeModel>(() => EdgeModel.Fit(_copy.Shrink(EdgeSide), _coarse, _coarseW, _coarseH));
        }

        // The background blurred with a disc of this share of the long side. The last one is kept: other sliders
        // are dragged far more often than this one.
        public Blurred Blur(float share)
        {
            lock (_gate)
            {
                if (_last is { } last && last.Share == share) return last.Result;
                // The stronger the blur, the smaller the copy it can be made on.
                int side = Math.Clamp((int)Math.Round(8 / share), SmallestBlurSide, CopySide);
                var small = _copy.Shrink(side);
                int longSide = Math.Max(small.Width, small.Height);
                var result = Blurred.Make(small, Edge, Math.Max(1, (int)Math.Round(share * longSide)));
                _last = (share, result);
                return result;
            }
        }
    }

    // Guided filter with a colour guide (He et al.): person = a . colour + b per window, so the colours of the
    // picture itself place the edge, far finer than the model's grid.
    internal sealed class EdgeModel(float[][] planes, int width, int height)
    {
        private const float Eps = 2e-4f, From = 0.15f, To = 0.85f;

        // How much of the photo at (u, v), 0..1 of its size, is person, given the colour there.
        public float Alpha(double u, double v, Rgb24 colour)
        {
            Corners(u, v, width, height, out int a, out int b, out int c, out int d, out float tx, out float ty);
            float q = At(planes[0]) * colour.R / 255f + At(planes[1]) * colour.G / 255f + At(planes[2]) * colour.B / 255f + At(planes[3]);
            float t = Math.Clamp((q - From) / (To - From), 0f, 1f);
            return t * t * (3 - 2 * t);

            float At(float[] plane)
            {
                float top = plane[a] + (plane[b] - plane[a]) * tx, bottom = plane[c] + (plane[d] - plane[c]) * tx;
                return top + (bottom - top) * ty;
            }
        }

        public static EdgeModel Fit(Reduced copy, float[] coarse, int coarseW, int coarseH)
        {
            int w = copy.Width, h = copy.Height, n = w * h;
            var red = new float[n]; var green = new float[n]; var blue = new float[n]; var mask = new float[n];
            for (int i = 0; i < n; i++)
            {
                var p = copy.Pixels[i];
                red[i] = p.R / 255f; green[i] = p.G / 255f; blue[i] = p.B / 255f;
                Corners((i % w + 0.5) / w, (i / w + 0.5) / h, coarseW, coarseH, out int a, out int b, out int c, out int d,
                    out float tx, out float ty);
                float top = coarse[a] + (coarse[b] - coarse[a]) * tx, bottom = coarse[c] + (coarse[d] - coarse[c]) * tx;
                mask[i] = top + (bottom - top) * ty;
            }
            int radius = Math.Max(2, Math.Max(w, h) / 64);
            float[] Mean(float[] plane) => SkinRetouch.Box(plane, w, h, radius);
            float[] MeanOf(float[] x, float[] y)
            {
                var product = new float[n];
                for (int i = 0; i < n; i++) product[i] = x[i] * y[i];
                return Mean(product);
            }
            float[] mr = Mean(red), mg = Mean(green), mb = Mean(blue), mm = Mean(mask);
            float[] rm = MeanOf(red, mask), gm = MeanOf(green, mask), bm = MeanOf(blue, mask);
            float[] rr = MeanOf(red, red), rg = MeanOf(red, green), rb = MeanOf(red, blue);
            float[] gg = MeanOf(green, green), gb = MeanOf(green, blue), bb = MeanOf(blue, blue);

            var ar = new float[n]; var ag = new float[n]; var ab = new float[n]; var offset = new float[n];
            for (int i = 0; i < n; i++)
            {
                // Covariance of the colours in the window, inverted by cofactors.
                double vrr = rr[i] - (double)mr[i] * mr[i] + Eps, vrg = rg[i] - (double)mr[i] * mg[i], vrb = rb[i] - (double)mr[i] * mb[i];
                double vgg = gg[i] - (double)mg[i] * mg[i] + Eps, vgb = gb[i] - (double)mg[i] * mb[i], vbb = bb[i] - (double)mb[i] * mb[i] + Eps;
                double i00 = vgg * vbb - vgb * vgb, i01 = vrb * vgb - vrg * vbb, i02 = vrg * vgb - vrb * vgg;
                double i11 = vrr * vbb - vrb * vrb, i12 = vrg * vrb - vrr * vgb, i22 = vrr * vgg - vrg * vrg;
                double det = vrr * i00 + vrg * i01 + vrb * i02;
                if (det <= 1e-15) { offset[i] = mm[i]; continue; } // rounding left no usable colours
                double cr = rm[i] - (double)mr[i] * mm[i], cg = gm[i] - (double)mg[i] * mm[i], cb = bm[i] - (double)mb[i] * mm[i];
                ar[i] = (float)((i00 * cr + i01 * cg + i02 * cb) / det);
                ag[i] = (float)((i01 * cr + i11 * cg + i12 * cb) / det);
                ab[i] = (float)((i02 * cr + i12 * cg + i22 * cb) / det);
                offset[i] = mm[i] - ar[i] * mr[i] - ag[i] * mg[i] - ab[i] * mb[i];
            }
            return new EdgeModel([Mean(ar), Mean(ag), Mean(ab), Mean(offset)], w, h);
        }
    }

    // A blurred background in linear light.
    internal sealed class Blurred(float[] values, int width, int height)
    {
        public void Sample(double u, double v, out float r, out float g, out float b)
        {
            Corners(u, v, width, height, out int i, out int j, out int k, out int l, out float tx, out float ty);
            r = At(0); g = At(1); b = At(2);

            float At(int channel)
            {
                float a0 = values[i * 3 + channel], a1 = values[k * 3 + channel];
                float top = a0 + (values[j * 3 + channel] - a0) * tx, bottom = a1 + (values[l * 3 + channel] - a1) * tx;
                return top + (bottom - top) * ty;
            }
        }

        // Mean over a disc, as a lens would, leaving the people out, so their colours do not smear into a halo.
        public static Blurred Make(Reduced copy, EdgeModel edge, int radius)
        {
            int w = copy.Width, h = copy.Height;
            var person = new float[w * h];
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++) person[y * w + x] = edge.Alpha((x + 0.5) / w, (y + 0.5) / h, copy.Pixels[y * w + x]);
            });
            // A band around the people is left out too.
            person = Grow(person, w, h, Math.Max(1, Math.Max(w, h) / 300));

            // Running sums along every row: red, green, blue and weight.
            var sums = new double[h][];
            Parallel.For(0, h, y =>
            {
                var s = new double[(w + 1) * 4];
                for (int x = 0; x < w; x++)
                {
                    var p = copy.Pixels[y * w + x];
                    double keep = 1 - person[y * w + x], k = keep * keep * keep + 1e-5;
                    int o = x * 4;
                    s[o + 4] = s[o] + ToLinear[p.R] * k; s[o + 5] = s[o + 1] + ToLinear[p.G] * k;
                    s[o + 6] = s[o + 2] + ToLinear[p.B] * k; s[o + 7] = s[o + 3] + k;
                }
                sums[y] = s;
            });
            var half = new int[2 * radius + 1];
            for (int d = -radius; d <= radius; d++)
                half[d + radius] = (int)Math.Round(Math.Sqrt((radius + 0.5) * (radius + 0.5) - d * d) - 0.5);

            var result = new float[w * h * 3];
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    double r = 0, g = 0, b = 0, total = 0;
                    for (int d = -radius; d <= radius; d++)
                    {
                        var s = sums[Math.Clamp(y + d, 0, h - 1)];
                        int from = Math.Max(0, x - half[d + radius]) * 4, to = (Math.Min(w - 1, x + half[d + radius]) + 1) * 4;
                        r += s[to] - s[from]; g += s[to + 1] - s[from + 1];
                        b += s[to + 2] - s[from + 2]; total += s[to + 3] - s[from + 3];
                    }
                    int i = (y * w + x) * 3;
                    result[i] = (float)(r / total); result[i + 1] = (float)(g / total); result[i + 2] = (float)(b / total);
                }
            });
            return new Blurred(result, w, h);
        }

        private static float[] Grow(float[] source, int w, int h, int radius)
        {
            var across = new float[source.Length];
            var result = new float[source.Length];
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    float most = 0f;
                    for (int i = Math.Max(0, x - radius); i <= Math.Min(w - 1, x + radius); i++) most = Math.Max(most, source[y * w + i]);
                    across[y * w + x] = most;
                }
            });
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    float most = 0f;
                    for (int i = Math.Max(0, y - radius); i <= Math.Min(h - 1, y + radius); i++) most = Math.Max(most, across[i * w + x]);
                    result[y * w + x] = most;
                }
            });
            return result;
        }
    }

    // The four cells of a grid around (u, v) and the shares between them.
    private static void Corners(double u, double v, int w, int h, out int a, out int b, out int c, out int d, out float tx, out float ty)
    {
        double fx = Math.Clamp(u * w - 0.5, 0, w - 1), fy = Math.Clamp(v * h - 0.5, 0, h - 1);
        int x0 = (int)fx, y0 = (int)fy;
        int x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
        a = y0 * w + x0; b = y0 * w + x1; c = y1 * w + x0; d = y1 * w + x1;
        tx = (float)(fx - x0); ty = (float)(fy - y0);
    }
}
