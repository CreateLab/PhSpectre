using System.Buffers;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Masking;

public sealed class MaskPlane
{
    private readonly byte[] _alpha;

    public Rectangle Bounds { get; }
    public bool IsEmpty => Bounds.Width <= 0 || Bounds.Height <= 0;
    internal int Bytes => _alpha.Length;

    internal MaskPlane(Rectangle bounds, byte[] alpha) => (Bounds, _alpha) = (bounds, alpha);

    public ReadOnlySpan<byte> Row(int y) => _alpha.AsSpan((y - Bounds.Y) * Bounds.Width, Bounds.Width);

    public byte At(int x, int y) => Bounds.Contains(x, y) ? Row(y)[x - Bounds.X] : (byte)0;
}

public sealed class MaskCache
{
    private const long Budget = 48 * 1024 * 1024;

    private sealed record Entry(PhotoMask Mask, GeometryMap Map, IMaskMaps? Maps, MaskPlane Plane);

    private readonly List<Entry> _planes = [];
    private readonly object _gate = new();

    internal BrushCache Brushes { get; } = new();

    public MaskPlane? Plane(PhotoMask mask, GeometryMap map, IMaskMaps? maps, CancellationToken ct = default)
    {
        lock (_gate)
        {
            int found = _planes.FindIndex(e => e.Mask.Id == mask.Id && e.Map == map && ReferenceEquals(e.Maps, maps) && e.Mask.SameShape(mask));
            if (found >= 0)
            {
                var entry = _planes[found];
                _planes.RemoveAt(found);
                _planes.Add(entry);
                return entry.Plane;
            }
        }
        var plane = MaskRaster.Compute(mask, map, maps, Brushes, ct);
        if (plane == null) return null;
        lock (_gate)
        {
            _planes.RemoveAll(e => e.Mask.Id == mask.Id && e.Map == map);
            _planes.Add(new Entry(mask, map, maps, plane));
            while (_planes.Count > 1 && _planes.Sum(e => (long)e.Plane.Bytes) > Budget) _planes.RemoveAt(0);
        }
        return plane;
    }

    public void Clear()
    {
        lock (_gate) _planes.Clear();
    }
}

internal static class MaskRaster
{
    public static MaskPlane? Compute(PhotoMask mask, GeometryMap map, IMaskMaps? maps, BrushCache brushes, CancellationToken ct)
    {
        var fields = new MaskField[mask.Components.Count];
        for (int i = 0; i < fields.Length; i++)
        {
            var component = mask.Components[i];
            MaskField? field = component switch
            {
                RadialComponent r => new RadialField(r, map.SourceWidth, map.SourceHeight),
                LinearComponent l => new LinearField(l, map.SourceWidth, map.SourceHeight),
                BrushComponent b => new BrushField(brushes.For(b, map.SourceWidth, map.SourceHeight)),
                _ => maps?.Raster(component) is { } raster ? new RasterField(raster, map.Lens) : null
            };
            if (field == null) return null;
            fields[i] = field;
        }

        var bounds = OutputBounds(mask, fields, map);
        if (bounds.Width <= 0 || bounds.Height <= 0) return new MaskPlane(Rectangle.Empty, []);
        int soft = MaskRenderer.SoftRadius(mask, Math.Max(map.SourceWidth, map.SourceHeight));
        if (soft > 0)
        {
            int reach = soft * MaskRenderer.BlurPasses;
            bounds = Rectangle.FromLTRB(Math.Max(0, bounds.Left - reach), Math.Max(0, bounds.Top - reach),
                Math.Min(map.Width, bounds.Right + reach), Math.Min(map.Height, bounds.Bottom + reach));
        }
        var alpha = new byte[bounds.Width * bounds.Height];
        Parallel.For(bounds.Top, bounds.Bottom, new ParallelOptions { CancellationToken = ct },
            () => (Sum: new float[bounds.Width], One: new float[bounds.Width]), (y, _, buffers) =>
            {
                var (u, v) = map.ToSource(bounds.X + 0.5, y + 0.5);
                var (nu, nv) = map.ToSource(bounds.X + 1.5, y + 0.5);
                var sum = buffers.Sum;
                var one = buffers.One;
                Array.Clear(sum);
                for (int i = 0; i < fields.Length; i++)
                {
                    fields[i].Row(u, v, nu - u, nv - v, one);
                    Combine(sum, one, mask.Components[i].Invert, i == 0 ? MaskOp.Add : mask.Components[i].Op);
                }
                var row = alpha.AsSpan((y - bounds.Y) * bounds.Width, bounds.Width);
                for (int x = 0; x < row.Length; x++)
                {
                    float a = mask.Invert ? 1f - sum[x] : sum[x];
                    row[x] = (byte)(Math.Clamp(a, 0f, 1f) * 255f + 0.5f);
                }
                return buffers;
            }, _ => { });
        if (soft > 0)
        {
            ct.ThrowIfCancellationRequested();
            var scratch = new byte[alpha.Length];
            for (int pass = 0; pass < MaskRenderer.BlurPasses; pass++) BoxBlur(alpha, scratch, bounds.Width, bounds.Height, soft);
        }
        return new MaskPlane(bounds, alpha);
    }

    private static void BoxBlur(byte[] data, byte[] scratch, int w, int h, int r)
    {
        int span = r * 2 + 1;
        Parallel.For(0, h, y =>
        {
            int row = y * w;
            int sum = 0;
            for (int i = -r; i <= r; i++) sum += data[row + Math.Clamp(i, 0, w - 1)];
            for (int x = 0; x < w; x++)
            {
                scratch[row + x] = (byte)((sum + span / 2) / span);
                sum += data[row + Math.Min(w - 1, x + r + 1)] - data[row + Math.Max(0, x - r)];
            }
        });
        Parallel.For(0, w, x =>
        {
            int sum = 0;
            for (int i = -r; i <= r; i++) sum += scratch[Math.Clamp(i, 0, h - 1) * w + x];
            for (int y = 0; y < h; y++)
            {
                data[y * w + x] = (byte)((sum + span / 2) / span);
                sum += scratch[Math.Min(h - 1, y + r + 1) * w + x] - scratch[Math.Max(0, y - r) * w + x];
            }
        });
    }

    internal static void Combine(Span<float> sum, ReadOnlySpan<float> values, bool invert, MaskOp op)
    {
        for (int i = 0; i < sum.Length; i++)
        {
            float v = invert ? 1f - values[i] : values[i];
            sum[i] = op switch
            {
                MaskOp.Subtract => sum[i] * (1f - v),
                MaskOp.Intersect => sum[i] * v,
                _ => Math.Max(sum[i], v)
            };
        }
    }

    private static Rectangle OutputBounds(PhotoMask mask, MaskField[] fields, GeometryMap map)
    {
        var frame = new Rectangle(0, 0, map.Width, map.Height);
        var whole = new RectangleF(0, 0, 1, 1);
        var area = RectangleF.Empty;
        for (int i = 0; i < fields.Length; i++)
        {
            var own = mask.Components[i].Invert ? whole : fields[i].Bounds;
            var op = i == 0 ? MaskOp.Add : mask.Components[i].Op;
            if (op == MaskOp.Add) area = area.IsEmpty ? own : own.IsEmpty ? area : RectangleF.Union(area, own);
            else if (op == MaskOp.Intersect) area = area.IsEmpty || own.IsEmpty ? RectangleF.Empty : RectangleF.Intersect(area, own);
        }
        if (mask.Invert) return frame;
        if (area.IsEmpty) return Rectangle.Empty;
        if (area.Contains(whole)) return frame;

        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        foreach (var (u, v) in new[] { (area.Left, area.Top), (area.Right, area.Top), (area.Left, area.Bottom), (area.Right, area.Bottom) })
        {
            var (x, y) = map.ToOutput(u, v);
            (left, right) = (Math.Min(left, x), Math.Max(right, x));
            (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
        }
        var box = Rectangle.FromLTRB((int)Math.Clamp(Math.Floor(left) - 1, 0, map.Width), (int)Math.Clamp(Math.Floor(top) - 1, 0, map.Height),
            (int)Math.Clamp(Math.Ceiling(right) + 1, 0, map.Width), (int)Math.Clamp(Math.Ceiling(bottom) + 1, 0, map.Height));
        return box;
    }
}

public static class MaskRenderer
{
    internal const float SoftReach = 0.012f;
    internal const int BlurPasses = 2;
    private const float SigmaReach = 3f;
    private const int ReachPad = 2;

    internal static int SoftRadius(PhotoMask mask, int sourceLongSide) =>
        mask.Softness > 0f ? (int)Math.Ceiling(mask.Softness / 100f * SoftReach * sourceLongSide) : 0;

    internal static int SoftMargin(PhotoMask mask, int sourceLongSide) => SoftRadius(mask, sourceLongSide) * BlurPasses;

    private const int BandHeight = 256;

    public static void Apply(Image<Rgb24> toned, MaskSet set, GeometryMap map, IMaskMaps? maps = null, MaskCache? cache = null,
        int photoLongSide = 0, CancellationToken ct = default, Point origin = default, float denoised = 0f)
    {
        ArgumentNullException.ThrowIfNull(toned);
        ArgumentNullException.ThrowIfNull(set);
        if (toned.Width != map.Width || toned.Height != map.Height)
            throw new ArgumentException("The geometry map does not match the picture.", nameof(map));
        cache ??= new MaskCache();
        int longSide = photoLongSide > 0 ? photoLongSide : Math.Max(toned.Width, toned.Height);
        foreach (var mask in set.Items)
        {
            if (!mask.IsActive) continue;
            ct.ThrowIfCancellationRequested();
            var plane = cache.Plane(mask, map, maps, ct);
            if (plane == null || plane.IsEmpty) continue;
            var local = mask.Adjust.ToPhotoAdjust();
            if (local.Sharpness > 0f || local.Clarity != 0f) Sharpened(toned, plane, local, mask.Amount, longSide, origin, denoised, ct);
            else if (local.ToneRows() is { } tone) Toned(toned, plane, tone, mask.Amount, ct);
        }
    }

    private static void Toned(Image<Rgb24> img, MaskPlane plane, PhotoAdjust.RowTone tone, float amount, CancellationToken ct)
    {
        var bounds = plane.Bounds;
        Parallel.For(bounds.Top, bounds.Bottom, new ParallelOptions { CancellationToken = ct }, y =>
        {
            var alpha = plane.Row(y);
            int first = alpha.IndexOfAnyExcept((byte)0);
            if (first < 0) return;
            int length = alpha.LastIndexOfAnyExcept((byte)0) - first + 1;
            var row = img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span.Slice(bounds.X + first, length);
            var buffer = ArrayPool<Rgb24>.Shared.Rent(length);
            var local = buffer.AsSpan(0, length);
            row.CopyTo(local);
            tone(local);
            Blend(row, local, alpha.Slice(first, length), amount);
            ArrayPool<Rgb24>.Shared.Return(buffer);
        });
    }

    private static void Sharpened(Image<Rgb24> img, MaskPlane plane, PhotoAdjust local, float amount, int longSide, Point origin, float denoised, CancellationToken ct)
    {
        var bounds = plane.Bounds;
        int context = (local.Clarity != 0f ? ClarityContext(longSide) : 0) + (local.Sharpness > 0f ? SharpenContext(longSide) : 0);
        int height = Math.Max(BandHeight, context * 2);
        int left = Math.Max(0, bounds.Left - context), right = Math.Min(img.Width, bounds.Right + context);
        var tone = local.ToneRows();
        var above = new Dictionary<int, Rgb24[]>();
        for (int y0 = bounds.Top; y0 < bounds.Bottom; y0 += height)
        {
            ct.ThrowIfCancellationRequested();
            int y1 = Math.Min(y0 + height, bounds.Bottom);
            int from = Math.Max(0, y0 - context), to = Math.Min(img.Height, y1 + context);
            using var band = new Image<Rgb24>(right - left, to - from);
            Parallel.For(from, to, y =>
            {
                var target = band.Frames.RootFrame.DangerousGetPixelRowMemory(y - from).Span;
                if (above.TryGetValue(y, out var original)) original.CopyTo(target);
                else img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span[left..right].CopyTo(target);
                tone?.Invoke(target);
            });
            if (local.Clarity != 0f) PhotoAdjust.AddClarity(band, local.Clarity / 100f, longSide, new Point(origin.X + left, origin.Y + from));
            if (local.Sharpness > 0f) PhotoAdjust.Sharpen(band, local.Sharpness / 100f, longSide, denoised);

            above.Clear();
            for (int y = Math.Max(bounds.Top, y1 - context); y < y1; y++)
                above[y] = img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span[left..right].ToArray();

            int start = y0;
            Parallel.For(start, y1, y =>
            {
                var row = img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span.Slice(bounds.X, bounds.Width);
                var done = band.Frames.RootFrame.DangerousGetPixelRowMemory(y - from).Span.Slice(bounds.X - left, bounds.Width);
                Blend(row, done, plane.Row(y), amount);
            });
        }
    }

    internal static int ClarityContext(int longSide) => Context(PhotoAdjust.ClaritySigma(longSide));

    internal static int DehazeContext(int longSide) => Context(PhotoAdjust.DehazeSigma(longSide));

    internal static int SharpenContext(int longSide) => Context(PhotoAdjust.SharpenSigma(longSide));

    private static int Context(float sigma) => (int)MathF.Ceiling(sigma * SigmaReach) + ReachPad;

    private static void Blend(Span<Rgb24> row, ReadOnlySpan<Rgb24> local, ReadOnlySpan<byte> alpha, float amount)
    {
        float scale = amount / 255f;
        for (int x = 0; x < row.Length; x++)
        {
            if (alpha[x] == 0) continue;
            float w = alpha[x] * scale;
            var b = row[x];
            var l = local[x];
            row[x] = new Rgb24(Rendering.ToneMath.Lerp(b.R, l.R, w), Rendering.ToneMath.Lerp(b.G, l.G, w), Rendering.ToneMath.Lerp(b.B, l.B, w));
        }

    }
}
