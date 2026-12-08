using PhSpectre.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Rendering;

public sealed record FocusStackOptions(int MaxDimension = 8000, int Strength = 24, int Radius = 3, bool Align = true);

public readonly record struct FrameAlignment(float Scale, float ShiftX, float ShiftY)
{
    public static FrameAlignment Identity => new(1f, 0f, 0f);

    public bool IsIdentity => MathF.Abs(Scale - 1f) < 1e-5f && MathF.Abs(ShiftX) < 1e-5f && MathF.Abs(ShiftY) < 1e-5f;
}

public static class FocusStacker
{
    private const float Epsilon = 0.01f;
    private const float MaxScale = 1.3f;
    private const float MinScale = 1f / MaxScale;
    private const float MaxShift = 0.1f;
    private const float ScanStep = 0.01f;
    private const int ScanSteps = 26;
    private static readonly int[] AlignSides = [256, 800, 2000];

    public static Image<Rgb24> Stack(
        IReadOnlyList<string> paths,
        FocusStackOptions options,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Stack(paths.Count, i => ImageLoader.LoadWorkingCopy(paths[i], options.MaxDimension), options, progress, cancellationToken);
    }

    public static Image<Rgb24> Stack(
        int count,
        Func<int, Image<Rgb24>> load,
        FocusStackOptions options,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(options);
        if (count < 1) throw new ArgumentException("At least one frame is required.", nameof(count));

        int power = Math.Clamp(options.Strength, 1, 64);
        int radius = Math.Clamp(options.Radius, 1, 12);

        var reference = ReadPixels(load(0), out int width, out int height, null, null);
        int total = width * height;
        var accumulated = new float[total * 3];
        var weightSum = new float[total];
        var peak = new float[total];
        var gray = new float[total];
        var scratch = new float[total];
        var weight = new float[total];
        var blurTemp = new float[total];
        var warped = new Rgb24[total];

        Alignment.Level[]? referenceLevels = options.Align && count > 1 ? Alignment.BuildLevels(reference, width, height) : null;

        for (int index = 0; index < count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Rgb24[] frame = index == 0 ? reference : ReadPixels(load(index), out _, out _, width, height);
            var mapping = FrameAlignment.Identity;
            if (index > 0 && referenceLevels is not null)
                mapping = Alignment.Estimate(referenceLevels, Alignment.BuildLevels(frame, width, height), cancellationToken);

            var source = frame;
            if (!mapping.IsIdentity)
            {
                Warp(frame, warped, width, height, mapping);
                source = warped;
            }

            FillGray(source, gray);
            Sharpness(gray, scratch, weight, blurTemp, width, height, radius, power);
            Accumulate(source, weight, peak, power, accumulated, weightSum, width, height, mapping);

            progress?.Report((index + 1d) / count);
        }

        var output = new Rgb24[total];
        Parallel.For(0, height, y =>
        {
            for (int i = y * width; i < (y + 1) * width; i++)
            {
                float inverse = 1f / weightSum[i];
                output[i] = new Rgb24(
                    ToByte(accumulated[i * 3] * inverse),
                    ToByte(accumulated[i * 3 + 1] * inverse),
                    ToByte(accumulated[i * 3 + 2] * inverse));
            }
        });
        return Image.LoadPixelData<Rgb24>(output, width, height);
    }

    internal static FrameAlignment EstimateAlignment(Rgb24[] reference, Rgb24[] frame, int width, int height, CancellationToken cancellationToken = default) =>
        Alignment.Estimate(Alignment.BuildLevels(reference, width, height), Alignment.BuildLevels(frame, width, height), cancellationToken);

    private static Rgb24[] ReadPixels(Image<Rgb24> image, out int width, out int height, int? expectedWidth, int? expectedHeight)
    {
        using (image)
        {
            if (expectedWidth is { } w && expectedHeight is { } h && (image.Width != w || image.Height != h))
            {
                if (Math.Abs((double)image.Width / image.Height / ((double)w / h) - 1) > 0.02)
                    throw new InvalidOperationException("All frames of a focus stack must have the same proportions.");
                image.Mutate(ctx => ctx.Resize(w, h));
            }
            width = image.Width;
            height = image.Height;
            var pixels = new Rgb24[width * height];
            image.CopyPixelDataTo(pixels);
            return pixels;
        }
    }

    private static void FillGray(Rgb24[] source, float[] gray) =>
        Parallel.For(0, (source.Length + 4095) / 4096, block =>
        {
            int end = Math.Min(source.Length, (block + 1) * 4096);
            for (int i = block * 4096; i < end; i++)
            {
                var p = source[i];
                gray[i] = 0.299f * p.R + 0.587f * p.G + 0.114f * p.B;
            }
        });

    private static void Sharpness(float[] gray, float[] scratch, float[] weight, float[] blurTemp, int width, int height, int radius, int power)
    {
        Parallel.For(0, height, y =>
        {
            int up = Math.Max(y - 1, 0), down = Math.Min(y + 1, height - 1);
            for (int x = 0; x < width; x++)
            {
                int left = Math.Max(x - 1, 0), right = Math.Min(x + 1, width - 1);
                float c = gray[y * width + x];
                float lap = 4f * c - gray[y * width + left] - gray[y * width + right] - gray[up * width + x] - gray[down * width + x];
                scratch[y * width + x] = MathF.Max(MathF.Abs(lap) * (1f / 255f) - 0.015f, 0f);
            }
        });

        BoxBlur(scratch, weight, blurTemp, width, height, radius);
        BoxBlur(weight, scratch, blurTemp, width, height, radius);

        Parallel.For(0, height, y =>
        {
            for (int i = y * width; i < (y + 1) * width; i++)
                weight[i] = scratch[i] + Epsilon;
        });
    }

    private static float IntPow(float value, int power)
    {
        float result = 1f;
        float factor = value;
        while (power > 0)
        {
            if ((power & 1) != 0) result *= factor;
            factor *= factor;
            power >>= 1;
        }
        return result;
    }

    internal static void BoxBlur(float[] source, float[] destination, float[] horizontal, int width, int height, int radius)
    {
        Parallel.For(0, height, y =>
        {
            int row = y * width;
            float window = 0;
            for (int k = -radius; k <= radius; k++)
                window += source[row + Math.Clamp(k, 0, width - 1)];
            float norm = 1f / (2 * radius + 1);
            for (int x = 0; x < width; x++)
            {
                horizontal[row + x] = window * norm;
                window += source[row + Math.Min(x + radius + 1, width - 1)] - source[row + Math.Max(x - radius, 0)];
            }
        });

        const int ColumnBlock = 32;
        Parallel.For(0, (width + ColumnBlock - 1) / ColumnBlock, block =>
        {
            int start = block * ColumnBlock;
            int end = Math.Min(width, start + ColumnBlock);
            float norm = 1f / (2 * radius + 1);
            for (int x = start; x < end; x++)
            {
                float window = 0;
                for (int k = -radius; k <= radius; k++)
                    window += horizontal[Math.Clamp(k, 0, height - 1) * width + x];
                for (int y = 0; y < height; y++)
                {
                    destination[y * width + x] = window * norm;
                    window += horizontal[Math.Min(y + radius + 1, height - 1) * width + x] - horizontal[Math.Max(y - radius, 0) * width + x];
                }
            }
        });
    }

    private static void Accumulate(Rgb24[] source, float[] weight, float[] peak, int power, float[] accumulated, float[] weightSum, int width, int height, FrameAlignment mapping)
    {
        bool identity = mapping.IsIdentity;
        Parallel.For(0, height, y =>
        {
            float v = (y + 0.5f) / height - 0.5f;
            bool rowInside = identity || MathF.Abs(mapping.Scale * v + mapping.ShiftY) <= 0.5f;
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                float s = weight[i];
                if (!identity)
                {
                    float u = (x + 0.5f) / width - 0.5f;
                    if (!rowInside || MathF.Abs(mapping.Scale * u + mapping.ShiftX) > 0.5f) continue;
                }
                float w;
                float best = peak[i];
                if (s > best)
                {
                    float shrink = best > 0f ? IntPow(best / s, power) : 0f;
                    accumulated[i * 3] *= shrink;
                    accumulated[i * 3 + 1] *= shrink;
                    accumulated[i * 3 + 2] *= shrink;
                    weightSum[i] *= shrink;
                    peak[i] = s;
                    w = 1f;
                }
                else w = IntPow(s / best, power);
                var p = source[i];
                accumulated[i * 3] += w * p.R;
                accumulated[i * 3 + 1] += w * p.G;
                accumulated[i * 3 + 2] += w * p.B;
                weightSum[i] += w;
            }
        });
    }

    internal static void Warp(Rgb24[] source, Rgb24[] destination, int width, int height, FrameAlignment mapping)
    {
        Parallel.For(0, height, y =>
        {
            float v = mapping.Scale * ((y + 0.5f) / height - 0.5f) + mapping.ShiftY;
            float fy = (v + 0.5f) * height - 0.5f;
            for (int x = 0; x < width; x++)
            {
                float u = mapping.Scale * ((x + 0.5f) / width - 0.5f) + mapping.ShiftX;
                float fx = (u + 0.5f) * width - 0.5f;
                destination[y * width + x] = SampleRgb(source, width, height, fx, fy);
            }
        });
    }

    private static Rgb24 SampleRgb(Rgb24[] source, int width, int height, float x, float y)
    {
        x = Math.Clamp(x, 0f, width - 1f);
        y = Math.Clamp(y, 0f, height - 1f);
        int x0 = (int)x, y0 = (int)y;
        int x1 = Math.Min(x0 + 1, width - 1), y1 = Math.Min(y0 + 1, height - 1);
        float tx = x - x0, ty = y - y0;
        var a = source[y0 * width + x0];
        var b = source[y0 * width + x1];
        var c = source[y1 * width + x0];
        var d = source[y1 * width + x1];
        return new Rgb24(
            Bilinear(a.R, b.R, c.R, d.R, tx, ty),
            Bilinear(a.G, b.G, c.G, d.G, tx, ty),
            Bilinear(a.B, b.B, c.B, d.B, tx, ty));
    }

    private static byte Bilinear(byte a, byte b, byte c, byte d, float tx, float ty)
    {
        float top = a + (b - a) * tx;
        float bottom = c + (d - c) * tx;
        return ToByte(top + (bottom - top) * ty);
    }

    private static byte ToByte(float value) => (byte)Math.Clamp((int)(value + 0.5f), 0, 255);

    private static class Alignment
    {
        internal sealed record Level(int Width, int Height, float[] Data);

        internal static Level[] BuildLevels(Rgb24[] pixels, int width, int height)
        {
            var gray = new float[pixels.Length];
            FillGray(pixels, gray);
            int longSide = Math.Max(width, height);
            var levels = new List<Level>();
            foreach (int side in AlignSides)
            {
                bool last = side >= longSide;
                levels.Add(Downscale(gray, width, height, last ? longSide : side));
                if (last) break;
            }
            return levels.ToArray();
        }

        private static Level Downscale(float[] gray, int width, int height, int longSide)
        {
            double factor = (double)Math.Max(width, height) / longSide;
            int w = Math.Max(8, (int)Math.Round(width / factor));
            int h = Math.Max(8, (int)Math.Round(height / factor));
            var data = new float[w * h];
            Parallel.For(0, h, y =>
            {
                int sy0 = (int)(y * (double)height / h);
                int sy1 = Math.Max(sy0 + 1, (int)((y + 1) * (double)height / h));
                for (int x = 0; x < w; x++)
                {
                    int sx0 = (int)(x * (double)width / w);
                    int sx1 = Math.Max(sx0 + 1, (int)((x + 1) * (double)width / w));
                    float sum = 0;
                    for (int sy = sy0; sy < sy1; sy++)
                    for (int sx = sx0; sx < sx1; sx++)
                        sum += gray[sy * width + sx];
                    data[y * w + x] = sum / ((sy1 - sy0) * (sx1 - sx0));
                }
            });
            var blurred = new float[data.Length];
            BoxBlur(data, blurred, new float[data.Length], w, h, 1);
            return new Level(w, h, blurred);
        }

        internal static FrameAlignment Estimate(Level[] reference, Level[] frame, CancellationToken cancellationToken = default)
        {
            var current = FrameAlignment.Identity;
            double bestCost = double.MaxValue;
            for (int k = -ScanSteps; k <= ScanSteps; k++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var candidate = new FrameAlignment(MathF.Exp(k * ScanStep), 0f, 0f);
                double cost = Cost(reference[0], frame[0], candidate);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    current = candidate;
                }
            }
            float scaleStep = 0.008f, shiftStep = 0.01f;
            for (int i = 0; i < Math.Min(reference.Length, frame.Length); i++)
            {
                int side = Math.Max(reference[i].Width, reference[i].Height);
                float minScale = 0.5f / side, minShift = 0.1f / side;
                current = Refine(reference[i], frame[i], current, scaleStep, shiftStep, minScale, minShift, cancellationToken);
                scaleStep = Math.Max(scaleStep / 4f, minScale * 4f);
                shiftStep = Math.Max(shiftStep / 4f, minShift * 4f);
            }
            return current;
        }

        private static FrameAlignment Refine(Level reference, Level frame, FrameAlignment start, float scaleStep, float shiftStep, float minScale, float minShift, CancellationToken cancellationToken)
        {
            var current = start;
            double best = Cost(reference, frame, current);
            for (int iteration = 0; iteration < 400 && (scaleStep >= minScale || shiftStep >= minShift); iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                FrameAlignment? next = null;
                foreach (var candidate in Neighbours(current, scaleStep, shiftStep))
                {
                    double cost = Cost(reference, frame, candidate);
                    if (cost < best - 1e-9)
                    {
                        best = cost;
                        next = candidate;
                    }
                }
                if (next is { } improved) current = improved;
                else
                {
                    scaleStep /= 2f;
                    shiftStep /= 2f;
                }
            }
            return current;
        }

        private static IEnumerable<FrameAlignment> Neighbours(FrameAlignment c, float scaleStep, float shiftStep)
        {
            yield return c with { Scale = Math.Clamp(c.Scale + scaleStep, MinScale, MaxScale) };
            yield return c with { Scale = Math.Clamp(c.Scale - scaleStep, MinScale, MaxScale) };
            yield return c with { ShiftX = Math.Clamp(c.ShiftX + shiftStep, -MaxShift, MaxShift) };
            yield return c with { ShiftX = Math.Clamp(c.ShiftX - shiftStep, -MaxShift, MaxShift) };
            yield return c with { ShiftY = Math.Clamp(c.ShiftY + shiftStep, -MaxShift, MaxShift) };
            yield return c with { ShiftY = Math.Clamp(c.ShiftY - shiftStep, -MaxShift, MaxShift) };
        }

        private static double Cost(Level reference, Level frame, FrameAlignment m)
        {
            int w = reference.Width, h = reference.Height;
            int x0 = (int)(w * 0.1), x1 = (int)(w * 0.9), y0 = (int)(h * 0.1), y1 = (int)(h * 0.9);
            var rowSum = new double[h];
            var rowSquares = new double[h];
            var rowCount = new int[h];
            Parallel.For(y0, y1, y =>
            {
                float v = m.Scale * ((y + 0.5f) / h - 0.5f) + m.ShiftY;
                if (MathF.Abs(v) > 0.5f) return;
                float fy = (v + 0.5f) * h - 0.5f;
                double sum = 0, squares = 0;
                int n = 0;
                for (int x = x0; x < x1; x++)
                {
                    float u = m.Scale * ((x + 0.5f) / w - 0.5f) + m.ShiftX;
                    if (MathF.Abs(u) > 0.5f) continue;
                    float fx = (u + 0.5f) * w - 0.5f;
                    float d = SampleGray(frame, fx, fy) - reference.Data[y * w + x];
                    sum += d;
                    squares += d * d;
                    n++;
                }
                rowSum[y] = sum;
                rowSquares[y] = squares;
                rowCount[y] = n;
            });
            double totalSum = rowSum.Sum(), totalSquares = rowSquares.Sum();
            int count = rowCount.Sum();
            if (count < 16) return double.MaxValue;
            double mean = totalSum / count;
            return totalSquares / count - mean * mean;
        }

        private static float SampleGray(Level level, float x, float y)
        {
            x = Math.Clamp(x, 0f, level.Width - 1f);
            y = Math.Clamp(y, 0f, level.Height - 1f);
            int x0 = (int)x, y0 = (int)y;
            int x1 = Math.Min(x0 + 1, level.Width - 1), y1 = Math.Min(y0 + 1, level.Height - 1);
            float tx = x - x0, ty = y - y0;
            float top = level.Data[y0 * level.Width + x0] * (1 - tx) + level.Data[y0 * level.Width + x1] * tx;
            float bottom = level.Data[y1 * level.Width + x0] * (1 - tx) + level.Data[y1 * level.Width + x1] * tx;
            return top * (1 - ty) + bottom * ty;
        }
    }
}
