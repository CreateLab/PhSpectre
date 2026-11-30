using SixLabors.ImageSharp;

namespace PhSpectre.Masking;

internal sealed class BrushGrid
{
    public const int LongSide = 2048;

    private readonly ushort[] _values;

    public IReadOnlyList<BrushStroke> Strokes { get; }
    public int Width { get; }
    public int Height { get; }
    public RectangleF Bounds { get; }

    private BrushGrid(ushort[] values, int width, int height, RectangleF bounds, IReadOnlyList<BrushStroke> strokes)
    {
        _values = values;
        (Width, Height) = (width, height);
        Bounds = bounds;
        Strokes = strokes;
    }

    public static (int Width, int Height) SizeFor(int sourceW, int sourceH)
    {
        double scale = (double)LongSide / Math.Max(sourceW, sourceH);
        return (Math.Max(1, (int)Math.Round(sourceW * scale)), Math.Max(1, (int)Math.Round(sourceH * scale)));
    }

    public static BrushGrid Empty(int width, int height) => new(new ushort[width * height], width, height, RectangleF.Empty, []);

    public BrushGrid With(IReadOnlyList<BrushStroke> strokes)
    {
        var values = (ushort[])_values.Clone();
        var bounds = Bounds;
        for (int i = Strokes.Count; i < strokes.Count; i++)
        {
            var painted = Paint(values, strokes[i]);
            if (!strokes[i].Erase && !painted.IsEmpty) bounds = bounds.IsEmpty ? painted : RectangleF.Union(bounds, painted);
        }
        return new BrushGrid(values, Width, Height, bounds, strokes);
    }

    public bool Starts(IReadOnlyList<BrushStroke> strokes)
    {
        if (Strokes.Count > strokes.Count) return false;
        for (int i = 0; i < Strokes.Count; i++)
            if (!ReferenceEquals(Strokes[i], strokes[i]) && Strokes[i] != strokes[i]) return false;
        return true;
    }

    public float At(double u, double v)
    {
        double fx = Math.Clamp(u * Width - 0.5, 0, Width - 1), fy = Math.Clamp(v * Height - 0.5, 0, Height - 1);
        int x0 = (int)fx, y0 = (int)fy;
        int x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
        float tx = (float)(fx - x0), ty = (float)(fy - y0);
        float top = _values[y0 * Width + x0] + (_values[y0 * Width + x1] - _values[y0 * Width + x0]) * tx;
        float bottom = _values[y1 * Width + x0] + (_values[y1 * Width + x1] - _values[y1 * Width + x0]) * tx;
        return (top + (bottom - top) * ty) / ushort.MaxValue;
    }

    private RectangleF Paint(ushort[] values, BrushStroke stroke)
    {
        int count = stroke.Points.Count;
        if (count == 0 || stroke.Flow <= 0) return RectangleF.Empty;
        float radius = Math.Max(0.75f, stroke.Size * LongSide / 2f);
        float inner = Math.Max(0f, Math.Min(radius * (1f - stroke.Feather / 100f), radius - 1f));
        var points = new (float X, float Y)[count];
        for (int i = 0; i < count; i++) points[i] = (stroke.Points[i].X * Width, stroke.Points[i].Y * Height);

        float minX = points.Min(p => p.X), maxX = points.Max(p => p.X), minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        int left = Math.Max(0, (int)MathF.Floor(minX - radius)), right = Math.Min(Width, (int)MathF.Ceiling(maxX + radius) + 1);
        int top = Math.Max(0, (int)MathF.Floor(minY - radius)), bottom = Math.Min(Height, (int)MathF.Ceiling(maxY + radius) + 1);
        if (right <= left || bottom <= top) return RectangleF.Empty;

        float flow = stroke.Flow / 100f;
        Parallel.For(top, bottom, () => new float[right - left], (y, _, cover) =>
        {
            Array.Clear(cover);
            float cy = y + 0.5f;
            for (int s = 0; s < Math.Max(1, count - 1); s++)
            {
                var a = points[s];
                var b = points[Math.Min(s + 1, count - 1)];
                if (cy < MathF.Min(a.Y, b.Y) - radius || cy > MathF.Max(a.Y, b.Y) + radius) continue;
                int from = Math.Max(left, (int)MathF.Floor(MathF.Min(a.X, b.X) - radius));
                int to = Math.Min(right, (int)MathF.Ceiling(MathF.Max(a.X, b.X) + radius) + 1);
                float dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
                for (int x = from; x < to; x++)
                {
                    float px = x + 0.5f - a.X, py = cy - a.Y;
                    float t = length > 0f ? Math.Clamp((px * dx + py * dy) / length, 0f, 1f) : 0f;
                    float ex = px - dx * t, ey = py - dy * t, square = ex * ex + ey * ey;
                    if (square >= radius * radius || cover[x - left] >= 1f) continue;
                    float value = square <= inner * inner ? 1f : 1f - Rendering.ToneMath.Smooth(inner, radius, MathF.Sqrt(square));
                    if (value > cover[x - left]) cover[x - left] = value;
                }
            }
            for (int x = left; x < right; x++)
            {
                float f = cover[x - left] * flow;
                if (f <= 0f) continue;
                int i = y * Width + x;
                float old = values[i] / (float)ushort.MaxValue;
                float result = stroke.Erase ? old * (1f - f) : old + f * (1f - old);
                values[i] = (ushort)(Math.Clamp(result, 0f, 1f) * ushort.MaxValue + 0.5f);
            }
            return cover;
        }, _ => { });
        return RectangleF.FromLTRB((float)left / Width, (float)top / Height, (float)right / Width, (float)bottom / Height);
    }
}

internal sealed class BrushCache
{
    private const int Kept = 8;

    private readonly List<BrushGrid> _grids = [];
    private readonly object _gate = new();

    public BrushGrid For(BrushComponent brush, int sourceW, int sourceH)
    {
        var (w, h) = BrushGrid.SizeFor(sourceW, sourceH);
        lock (_gate)
        {
            BrushGrid? basis = null;
            foreach (var grid in _grids)
                if (grid.Width == w && grid.Height == h && grid.Starts(brush.Strokes)
                    && (basis == null || grid.Strokes.Count > basis.Strokes.Count)) basis = grid;
            if (basis != null && basis.Strokes.Count == brush.Strokes.Count)
            {
                _grids.Remove(basis);
                _grids.Add(basis);
                return basis;
            }
            var made = (basis ?? BrushGrid.Empty(w, h)).With(brush.Strokes);
            _grids.Add(made);
            if (_grids.Count > Kept) _grids.RemoveAt(0);
            return made;
        }
    }
}
