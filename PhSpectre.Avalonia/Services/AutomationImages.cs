using System;
using System.Collections.Generic;
using System.IO;
using PhSpectre.Masking;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Avalonia.Services;

internal static class AutomationImages
{
    private const int MinSide = 128, MaxSide = 1600, JpegQuality = 85;
    private const float TintOpacity = 0.55f;
    private static readonly Rgb24 Tint = new(255, 40, 90);

    public static byte[] AlphaOf(MaskPlane plane, int width, int height)
    {
        var alpha = new byte[width * height];
        for (int y = Math.Max(0, plane.Bounds.Top); y < Math.Min(height, plane.Bounds.Bottom); y++)
        {
            var row = plane.Row(y);
            row[..Math.Min(row.Length, width - plane.Bounds.X)].CopyTo(alpha.AsSpan(y * width + plane.Bounds.X));
        }
        return alpha;
    }

    public static void TintMask(Image<Rgb24> image, byte[] alpha)
    {
        for (int y = 0; y < image.Height; y++)
        {
            var row = image.DangerousGetPixelRowMemory(y).Span;
            for (int x = 0; x < row.Length; x++)
            {
                float a = alpha[y * image.Width + x] / 255f * TintOpacity;
                var p = row[x];
                row[x] = new Rgb24((byte)(p.R * (1 - a) + Tint.R * a), (byte)(p.G * (1 - a) + Tint.G * a), (byte)(p.B * (1 - a) + Tint.B * a));
            }
        }
    }

    public static void DrawThirds(Image<Rgb24> image)
    {
        int thick = Math.Max(1, Math.Max(image.Width, image.Height) / 800);
        int[] xs = [image.Width / 3, image.Width * 2 / 3], ys = [image.Height / 3, image.Height * 2 / 3];
        for (int y = 0; y < image.Height; y++)
        {
            var row = image.DangerousGetPixelRowMemory(y).Span;
            bool whole = Array.Exists(ys, line => y >= line && y < line + thick);
            for (int x = 0; x < row.Length; x++)
                if (whole || Array.Exists(xs, line => x >= line && x < line + thick)) row[x] = new Rgb24(255, 220, 0);
        }
    }

    public static (byte[] Bytes, string MimeType) Encode(Image<Rgb24> image, int maxSide, bool jpeg)
    {
        int side = Math.Clamp(maxSide, MinSide, MaxSide), longest = Math.Max(image.Width, image.Height);
        if (longest > side)
        {
            double k = (double)side / longest;
            image.Mutate(c => c.Resize(Math.Max(1, (int)Math.Round(image.Width * k)), Math.Max(1, (int)Math.Round(image.Height * k))));
        }
        using var stream = new MemoryStream();
        if (jpeg) image.Save(stream, new JpegEncoder { Quality = JpegQuality });
        else image.Save(stream, new PngEncoder());
        return (stream.ToArray(), jpeg ? "image/jpeg" : "image/png");
    }

    public static Rectangle? RegionOf(IReadOnlyDictionary<string, double>? region, int width, int height)
    {
        if (region is not { Count: > 0 }) return null;
        var given = new Dictionary<string, double>(region, StringComparer.OrdinalIgnoreCase);
        foreach (var key in given.Keys)
            if (Array.IndexOf(MaskShapes.Area, key.ToLowerInvariant()) < 0)
                throw new InvalidOperationException($"Unknown region key '{key}'. Known: {string.Join(", ", MaskShapes.Area)}.");
        double Edge(string key, double fallback) => given.TryGetValue(key, out var v) ? Math.Clamp(v, 0, 1) : fallback;
        int l = (int)Math.Round(Edge("left", 0) * width), t = (int)Math.Round(Edge("top", 0) * height);
        int r = (int)Math.Round(Edge("right", 1) * width), b = (int)Math.Round(Edge("bottom", 1) * height);
        return r - l < 1 || b - t < 1 ? throw new InvalidOperationException("The region is empty.") : Rectangle.FromLTRB(l, t, r, b);
    }
}
