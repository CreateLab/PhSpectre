namespace PhSpectre.Rendering;

internal static class FilmGrain
{
    public const float DefaultSize = 25f;
    private const float Turn = 0.70710678f, SecondScale = 0.8f, Spread = 1.9f;

    public static float CellSize(int photoLongSide, float size = DefaultSize) =>
        MathF.Max(1f, photoLongSide / 1600f * (0.5f + Math.Clamp(size, 0f, 100f) / 50f));

    // Two layers, the second turned by 45 degrees, so the grain shows no square grid.
    public static float Sample(int x, int y, float cell)
    {
        if (cell <= 1f) return (ToneMath.Hash(x, y) - 0.5f) * 2f;
        float first = Value(x / cell, y / cell, 0);
        float s = cell * SecondScale;
        float second = Value((x - y) * Turn / s + 0.37f, (x + y) * Turn / s + 0.61f, 7919);
        return (first + second - 1f) * Spread;
    }

    private static float Value(float fx, float fy, int seed)
    {
        float gx = MathF.Floor(fx), gy = MathF.Floor(fy);
        int ix = (int)gx + seed, iy = (int)gy - seed;
        float tx = fx - gx, ty = fy - gy;
        tx = tx * tx * (3f - 2f * tx);
        ty = ty * ty * (3f - 2f * ty);
        float a = ToneMath.Hash(ix, iy), b = ToneMath.Hash(ix + 1, iy);
        float c = ToneMath.Hash(ix, iy + 1), d = ToneMath.Hash(ix + 1, iy + 1);
        float top = a + (b - a) * tx, bottom = c + (d - c) * tx;
        return top + (bottom - top) * ty;
    }
}
