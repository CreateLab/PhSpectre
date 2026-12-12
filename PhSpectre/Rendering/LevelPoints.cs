namespace PhSpectre.Rendering;

public sealed record LevelPoint(float R, float G, float B, float ToR, float ToG, float ToB)
{
    internal LevelPoint? Normalized() =>
        float.IsFinite(R) && float.IsFinite(G) && float.IsFinite(B) && float.IsFinite(ToR) && float.IsFinite(ToG) && float.IsFinite(ToB)
            ? new LevelPoint(Math.Clamp(R, 0f, 1f), Math.Clamp(G, 0f, 1f), Math.Clamp(B, 0f, 1f),
                Math.Clamp(ToR, 0f, 2f), Math.Clamp(ToG, 0f, 2f), Math.Clamp(ToB, 0f, 2f))
            : null;
}

public sealed record LevelPoints(LevelPoint? Black = null, LevelPoint? White = null)
{
    private const float LeastSpan = 0.05f;

    public static LevelPoints? Normalize(LevelPoints? points)
    {
        if (points == null) return null;
        var (black, white) = (points.Black?.Normalized(), points.White?.Normalized());
        return black == null && white == null ? null : new LevelPoints(black, white);
    }

    // May go above 1: a white point that makes up for a white balance needs headroom before the gain.
    internal float Map(float v, int channel)
    {
        var (x0, y0) = Black is { } b ? channel switch { 0 => (b.R, b.ToR), 1 => (b.G, b.ToG), _ => (b.B, b.ToB) } : (0f, 0f);
        var (x1, y1) = White is { } w ? channel switch { 0 => (w.R, w.ToR), 1 => (w.G, w.ToG), _ => (w.B, w.ToB) } : (1f, 1f);
        return Math.Max(0f, y0 + (v - x0) * (y1 - y0) / Math.Max(x1 - x0, LeastSpan));
    }
}
