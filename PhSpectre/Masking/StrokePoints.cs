using System.Buffers.Binary;

namespace PhSpectre.Masking;

public sealed class StrokePoints : IEquatable<StrokePoints>
{
    public const int MaxPoints = 2000;

    private const float Scale = 16384f;
    private const float Lowest = -0.5f, Highest = 1.5f;

    private readonly short[] _values;

    private StrokePoints(short[] values) => _values = values;

    public int Count => _values.Length / 2;

    public (float X, float Y) this[int index] => (_values[index * 2] / Scale, _values[index * 2 + 1] / Scale);

    public static StrokePoints From(IEnumerable<(float X, float Y)> points)
    {
        var values = new List<short>();
        foreach (var (x, y) in points)
        {
            if (!float.IsFinite(x) || !float.IsFinite(y)) continue;
            values.Add(Quantize(x));
            values.Add(Quantize(y));
            if (values.Count == MaxPoints * 2) break;
        }
        return new StrokePoints(values.ToArray());

        static short Quantize(float v) => (short)MathF.Round(Math.Clamp(v, Lowest, Highest) * Scale);
    }

    public static StrokePoints Simplified(IReadOnlyList<(float X, float Y)> points, double aspect, float spacing)
    {
        if (points.Count < 3) return From(points);
        if (!(spacing > 1e-6f)) spacing = 1e-6f;
        float across = (float)(aspect >= 1 ? 1 : aspect), down = (float)(aspect >= 1 ? 1 / aspect : 1);
        for (; ; spacing *= 1.5f)
        {
            var kept = new List<(float X, float Y)> { points[0] };
            for (int i = 1; i < points.Count - 1; i++)
            {
                float dx = (points[i].X - kept[^1].X) * across, dy = (points[i].Y - kept[^1].Y) * down;
                if (dx * dx + dy * dy >= spacing * spacing) kept.Add(points[i]);
            }
            kept.Add(points[^1]);
            if (kept.Count <= MaxPoints) return From(kept);
        }
    }

    public string ToBase64()
    {
        var bytes = new byte[_values.Length * 2];
        for (int i = 0; i < _values.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), _values[i]);
        return Convert.ToBase64String(bytes);
    }

    public static StrokePoints? FromBase64(string text)
    {
        var bytes = new byte[text.Length * 3 / 4 + 3];
        if (!Convert.TryFromBase64String(text, bytes, out int length) || length % 4 != 0 || length > MaxPoints * 4) return null;
        var values = new short[length / 2];
        for (int i = 0; i < values.Length; i++) values[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i * 2));
        return new StrokePoints(values);
    }

    public bool Equals(StrokePoints? other) => other != null && (ReferenceEquals(this, other) || _values.AsSpan().SequenceEqual(other._values));

    public override bool Equals(object? obj) => Equals(obj as StrokePoints);

    public override int GetHashCode() => _values.Length == 0 ? 0 : HashCode.Combine(_values.Length, _values[0], _values[1], _values[^2], _values[^1]);
}
