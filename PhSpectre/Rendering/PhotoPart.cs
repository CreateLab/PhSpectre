using PhSpectre.ColorGrading;
using PhSpectre.Masking;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Rendering;

public sealed record PartJob(PhotoAdjust Adjust, GradeStack? Look = null)
{
    public MaskSet? Masks { get; init; }
    public IMaskMaps? Maps { get; init; }
    public MaskCache? MaskCache { get; init; }
    public LightLog? Lights { get; init; }
    public NoiseReduction.NoiseProfile? Noise { get; init; }
    public SkinMask? Skin { get; init; }
    public float AiDenoise { get; init; }
    public AiTileCache? AiTiles { get; init; }
}

public static class PhotoPart
{
    private const int LookSharpenPasses = 3;
    private const int Reach = 3;
    private const double Edge = 1e-6;
    private const int EdgeSteps = 16;

    // The same pixels PhotoPipeline.Develop would give for this rectangle of its result.
    public static Image<Rgb24> Render(Image<Rgb24> photo, Rectangle output, PartJob job, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(photo);
        ArgumentNullException.ThrowIfNull(job);
        var adjust = job.Adjust.Normalized();
        var look = job.Look is { IsEmpty: false } l ? l : null;
        var map = GeometryMap.For(adjust, photo.Width, photo.Height);
        var frame = new Rectangle(0, 0, map.Width, map.Height);
        if (output.Width <= 0 || output.Height <= 0 || !frame.Contains(output)) throw new ArgumentOutOfRangeException(nameof(output));
        int longSide = Math.Max(map.Width, map.Height);

        int passes = (adjust.Sharpness > 0f ? 1 : 0) + (look != null ? LookSharpenPasses : 0)
            + (job.Masks?.Items.Count(m => m.IsActive && m.Adjust.Sharpness > 0f) ?? 0);
        int clarity = (adjust.Clarity != 0f ? 1 : 0) + (adjust.Texture != 0f ? 1 : 0) + (adjust.Defringe > 0f ? 1 : 0) + (look != null ? 1 : 0)
            + (job.Masks?.Items.Count(m => m.IsActive && m.Adjust.Clarity != 0f) ?? 0);
        int soft = job.Masks?.Items.Where(m => m.IsActive).Sum(m => Masking.MaskRenderer.SoftMargin(m, Math.Max(photo.Width, photo.Height))) ?? 0;
        bool dehazes = adjust.Dehaze != 0f || job.Look?.SavedDehazes == true;
        int margin = passes * Masking.MaskRenderer.SharpenContext(longSide) + clarity * Masking.MaskRenderer.ClarityContext(longSide) + soft
            + (dehazes ? Masking.MaskRenderer.DehazeContext(longSide) : 0);
        var padded = Rectangle.Intersect(new Rectangle(output.X - margin, output.Y - margin,
            output.Width + margin * 2, output.Height + margin * 2), frame);

        bool smoothsSkin = adjust.HasSkinSmoothing || look is { SmoothsSkin: true };
        bool cleans = adjust.HasCleaning || look is { Cleans: true };
        int context = smoothsSkin ? SkinRetouch.Context : cleans ? NoiseReduction.Context : 0;
        var lens = LensWarp.For(adjust, photo.Width, photo.Height);
        var from = SourceArea(map, lens, padded, context, photo.Width, photo.Height);
        if (adjust.Spots is { } spots) from = spots.Reach(from, photo.Width, photo.Height);

        var cleaner = job.AiDenoise > 0f && AiDenoiser.Current is { } current && current.Check() ? current : null;
        float denoised = cleaner != null ? job.AiDenoise / 100f : 0f;
        var piece = cleaner != null
            ? cleaner.Piece(photo, from, job.AiDenoise, job.AiTiles, ct)
            : photo.Clone(c => c.Crop(from));
        Image<Rgb24>? result = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            var noise = job.Noise ?? (cleans ? NoiseReduction.Measure(photo) : null);
            if (denoised > 0f) noise = noise?.AfterAiDenoise(denoised);
            var skin = job.Skin?.Piece(from, photo.Width, photo.Height);
            adjust.Profile?.Brighten(piece, from.X, from.Y, photo.Width, photo.Height);
            adjust.Spots?.Apply(piece, from.X, from.Y, photo.Width, photo.Height);
            adjust.CleanInPlace(piece, noise, skin);
            if (look is { Cleans: true }) look.Clean(piece, noise, skin);
            ct.ThrowIfCancellationRequested();

            result = Resample(piece, from.Location, map, lens, padded, adjust.Straighten != 0f || !lens.IsIdentity);
            var lights = job.Lights ?? new LightLog();
            var part = FramePart.Of(padded, frame.Size, lights);
            bool masked = job.Masks is { HasActive: true };
            (masked ? adjust.WithoutFinish() : adjust).ToneInPlace(result, true, longSide, part, denoised);
            if (masked)
            {
                MaskRenderer.Apply(result, job.Masks!, map.Part(padded), job.Maps, job.MaskCache, longSide, ct, padded.Location, denoised);
                adjust.FinishInPlace(result, longSide, part);
            }
            look?.Apply(result, photoLongSide: longSide, noise: noise, skin: skin, clean: false, frame: part, denoised: denoised);
            if (padded != output)
                result.Mutate(c => c.Crop(new Rectangle(output.X - padded.X, output.Y - padded.Y, output.Width, output.Height)));
            return result;
        }
        catch
        {
            result?.Dispose();
            throw;
        }
        finally { piece.Dispose(); }
    }

    private static Rectangle SourceArea(GeometryMap map, LensWarp lens, Rectangle output, int context, int w, int h)
    {
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        int steps = lens.IsIdentity ? 1 : EdgeSteps;
        for (int i = 0; i <= steps; i++)
        {
            double t = (double)i / steps;
            double x = output.Left + t * output.Width, y = output.Top + t * output.Height;
            foreach (var (px, py) in new[] { (x, (double)output.Top), (x, (double)output.Bottom), ((double)output.Left, y), ((double)output.Right, y) })
            {
                var (mu, mv) = map.ToSource(px, py);
                var (u, v) = lens.ToSource(mu, mv);
                (left, right) = (Math.Min(left, u * w), Math.Max(right, u * w));
                (top, bottom) = (Math.Min(top, v * h), Math.Max(bottom, v * h));
            }
        }
        const int align = NoiseReduction.Align;
        int x0 = Math.Clamp((int)Math.Floor(left + Edge) - Reach - context, 0, w - 1) / align * align;
        int y0 = Math.Clamp((int)Math.Floor(top + Edge) - Reach - context, 0, h - 1) / align * align;
        int x1 = Math.Clamp((int)Math.Ceiling(right - Edge) + Reach + context, x0 + 1, w);
        int y1 = Math.Clamp((int)Math.Ceiling(bottom - Edge) + Reach + context, y0 + 1, h);
        return new Rectangle(x0, y0, x1 - x0, y1 - y0);
    }

    internal static Image<Rgb24> Resample(Image<Rgb24> piece, Point at, GeometryMap map, LensWarp lens, Rectangle area, bool smooth)
    {
        var result = new Image<Rgb24>(area.Width, area.Height);
        Parallel.For(0, area.Height, y =>
        {
            var row = result.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < row.Length; x++)
            {
                var (mu, mv) = map.ToSource(area.X + x + 0.5, area.Y + y + 0.5);
                var (u, v) = lens.ToSource(mu, mv);
                double sx = u * map.SourceWidth - at.X, sy = v * map.SourceHeight - at.Y;
                row[x] = smooth ? Cubic(piece, sx - 0.5, sy - 0.5)
                    : piece.Frames.RootFrame.DangerousGetPixelRowMemory(Math.Clamp((int)sy, 0, piece.Height - 1))
                        .Span[Math.Clamp((int)sx, 0, piece.Width - 1)];
            }
        });
        return result;
    }

    internal static Rgb24 Cubic(Image<Rgb24> image, double x, double y)
    {
        int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
        Span<float> across = stackalloc float[4], down = stackalloc float[4];
        Weights((float)(x - ix), across);
        Weights((float)(y - iy), down);
        float r = 0, g = 0, b = 0;
        for (int j = 0; j < 4; j++)
        {
            var row = image.Frames.RootFrame.DangerousGetPixelRowMemory(Math.Clamp(iy + j - 1, 0, image.Height - 1)).Span;
            for (int i = 0; i < 4; i++)
            {
                var p = row[Math.Clamp(ix + i - 1, 0, image.Width - 1)];
                float w = across[i] * down[j];
                r += p.R * w; g += p.G * w; b += p.B * w;
            }
        }
        return new Rgb24(Byte(r), Byte(g), Byte(b));

        static byte Byte(float v) => (byte)Math.Clamp(v + 0.5f, 0f, 255f);

        static void Weights(float t, Span<float> w)
        {
            float t2 = t * t, t3 = t2 * t;
            w[0] = -0.5f * t3 + t2 - 0.5f * t;
            w[1] = 1.5f * t3 - 2.5f * t2 + 1f;
            w[2] = -1.5f * t3 + 2f * t2 + 0.5f * t;
            w[3] = 0.5f * t3 - 0.5f * t2;
        }
    }
}
