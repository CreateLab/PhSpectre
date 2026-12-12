using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

internal sealed class GuidedGrid
{
    private readonly float[] _a, _b;
    private readonly int _width, _height, _step, _firstX, _firstY;

    private GuidedGrid(float[] a, float[] b, int width, int height, int step, int firstX, int firstY) =>
        (_a, _b, _width, _height, _step, _firstX, _firstY) = (a, b, width, height, step, firstX, firstY);

    public static float Luma(Rgb24 p) => (0.299f * p.R + 0.587f * p.G + 0.114f * p.B) / 255f;

    public static float Darkest(Rgb24 p) => Math.Min(p.R, Math.Min(p.G, p.B)) / 255f;

    // Cells sit on the whole frame's grid, so every tile of one photo averages the same pixels into the same cell.
    public static GuidedGrid Fit(Image<Rgb24> img, Func<Rgb24, float> source, int radius, float eps, Point origin)
    {
        int w = img.Width, h = img.Height;
        int step = Math.Max(1, radius / 4);
        int firstX = Floor(origin.X, step), firstY = Floor(origin.Y, step);
        int gw = Floor(origin.X + w - 1, step) - firstX + 1, gh = Floor(origin.Y + h - 1, step) - firstY + 1;
        var guide = new float[gw * gh];
        var values = new float[gw * gh];
        var counts = new int[gw * gh];
        var rows = new object[gh];
        for (int i = 0; i < gh; i++) rows[i] = new object();
        Parallel.For(0, h, y =>
        {
            var row = img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            int cy = Floor(origin.Y + y, step) - firstY;
            var g = new float[gw];
            var v = new float[gw];
            var n = new int[gw];
            for (int x = 0; x < w; x++)
            {
                int cx = Floor(origin.X + x, step) - firstX;
                g[cx] += Luma(row[x]);
                v[cx] += source(row[x]);
                n[cx]++;
            }
            lock (rows[cy])
            {
                for (int cx = 0; cx < gw; cx++)
                {
                    guide[cy * gw + cx] += g[cx];
                    values[cy * gw + cx] += v[cx];
                    counts[cy * gw + cx] += n[cx];
                }
            }
        });
        for (int i = 0; i < guide.Length; i++)
        {
            float k = counts[i] > 0 ? 1f / counts[i] : 0f;
            guide[i] *= k;
            values[i] *= k;
        }
        var (a, b) = SkinRetouch.Coefficients(guide, values, gw, gh, Math.Max(1, radius / step), eps);
        return new GuidedGrid(a, b, gw, gh, step, firstX, firstY);
    }

    public float Smooth(int x, int y, float guide, Point origin)
    {
        float fx = (origin.X + x + 0.5f) / _step - 0.5f - _firstX, fy = (origin.Y + y + 0.5f) / _step - 0.5f - _firstY;
        fx = Math.Clamp(fx, 0f, _width - 1);
        fy = Math.Clamp(fy, 0f, _height - 1);
        int x0 = Math.Min((int)fx, _width - 2 < 0 ? 0 : _width - 2), y0 = Math.Min((int)fy, _height - 2 < 0 ? 0 : _height - 2);
        int x1 = Math.Min(x0 + 1, _width - 1), y1 = Math.Min(y0 + 1, _height - 1);
        float tx = fx - x0, ty = fy - y0;
        float a = Mix(_a, x0, x1, y0, y1, tx, ty), b = Mix(_b, x0, x1, y0, y1, tx, ty);
        return a * guide + b;
    }

    private float Mix(float[] f, int x0, int x1, int y0, int y1, float tx, float ty)
    {
        float top = f[y0 * _width + x0] + (f[y0 * _width + x1] - f[y0 * _width + x0]) * tx;
        float bottom = f[y1 * _width + x0] + (f[y1 * _width + x1] - f[y1 * _width + x0]) * tx;
        return top + (bottom - top) * ty;
    }

    private static int Floor(int value, int step) => value >= 0 ? value / step : -((-value + step - 1) / step);
}
