using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Rendering;

public enum PointKind { Gray, Black, White }

public enum PickOutcome { Applied, BrightnessOnly, OutOfRange, Clipped, TooDark, NotBright, NotDark }

public static class PointPick
{
    private const float PatchShare = 0.002f;
    private const float BlackTarget = 4f / 255f, WhiteTarget = 250f / 255f;
    private const float Blown = 253f / 255f, Murky = 0.08f, DarkestWhite = 0.55f, LightestBlack = 0.35f;
    private const float WhiteTintLimit = 0.3f, BlackTintLimit = 0.12f;

    public static bool Changed(PickOutcome outcome) => outcome is PickOutcome.Applied or PickOutcome.BrightnessOnly or PickOutcome.OutOfRange;

    // u and v are shares of the photo as decoded. The patch is read before any tone, so picking again does not drift.
    public static Vector3 Sample(Image<Rgb24> photo, PhotoAdjust adjust, double u, double v)
    {
        ArgumentNullException.ThrowIfNull(photo);
        ArgumentNullException.ThrowIfNull(adjust);
        int reach = Math.Max(2, (int)Math.Round(Math.Max(photo.Width, photo.Height) * PatchShare));
        int x = Math.Clamp((int)(u * photo.Width), 0, photo.Width - 1), y = Math.Clamp((int)(v * photo.Height), 0, photo.Height - 1);
        var area = Rectangle.Intersect(new Rectangle(x - reach, y - reach, reach * 2 + 1, reach * 2 + 1),
            new Rectangle(0, 0, photo.Width, photo.Height));
        using var patch = photo.Clone(c => c.Crop(area));
        adjust.Normalized().Profile?.Brighten(patch, area.X, area.Y, photo.Width, photo.Height);
        var red = new byte[area.Width * area.Height];
        var green = new byte[red.Length];
        var blue = new byte[red.Length];
        for (int row = 0, i = 0; row < patch.Height; row++)
            foreach (var p in patch.Frames.RootFrame.DangerousGetPixelRowMemory(row).Span)
            {
                (red[i], green[i], blue[i]) = (p.R, p.G, p.B);
                i++;
            }
        return new Vector3(Median(red), Median(green), Median(blue)) / 255f;

        static float Median(byte[] values)
        {
            Array.Sort(values);
            return values[values.Length / 2];
        }
    }

    public static (PhotoAdjust Adjust, PickOutcome Outcome) Apply(PhotoAdjust adjust, PointKind kind, Vector3 sample)
    {
        ArgumentNullException.ThrowIfNull(adjust);
        var a = adjust.Normalized();
        return kind == PointKind.Gray ? Gray(a, sample) : Endpoint(a, sample, kind == PointKind.White);
    }

    private static (PhotoAdjust, PickOutcome) Gray(PhotoAdjust a, Vector3 sample)
    {
        if (Math.Max(sample.X, Math.Max(sample.Y, sample.Z)) >= Blown) return (a, PickOutcome.Clipped);
        if (ToneMath.Luma(sample) < Murky) return (a, PickOutcome.TooDark);
        if (a.Points is { } points)
            sample = new Vector3(points.Map(sample.X, 0), points.Map(sample.Y, 1), points.Map(sample.Z, 2));
        var (temperature, tint) = Neutralizing(new Vector3(ToneMath.SrgbToLinear(sample.X), ToneMath.SrgbToLinear(sample.Y),
            ToneMath.SrgbToLinear(sample.Z)));
        float max = PhotoAdjust.MaxWhiteBalance;
        var outcome = Math.Abs(temperature) > max || Math.Abs(tint) > max ? PickOutcome.OutOfRange : PickOutcome.Applied;
        return (a with
        {
            Temperature = MathF.Round(Math.Clamp(temperature, -max, max)),
            Tint = MathF.Round(Math.Clamp(tint, -max, max)),
        }, outcome);
    }

    internal static (float Temperature, float Tint) Neutralizing(Vector3 linear)
    {
        float r = MathF.Log2(Math.Max(linear.X, 1e-4f)), g = MathF.Log2(Math.Max(linear.Y, 1e-4f)), b = MathF.Log2(Math.Max(linear.Z, 1e-4f));
        return ((b - r) / 0.006f, (g - (r + b) / 2f) / 0.003f);
    }

    private static (PhotoAdjust, PickOutcome) Endpoint(PhotoAdjust a, Vector3 sample, bool white)
    {
        float luma = ToneMath.Luma(sample);
        if (white && luma < DarkestWhite) return (a, PickOutcome.NotBright);
        if (!white && luma > LightestBlack) return (a, PickOutcome.NotDark);

        float high = Math.Max(sample.X, Math.Max(sample.Y, sample.Z)), low = Math.Min(sample.X, Math.Min(sample.Y, sample.Z));
        bool coloured = white ? (high - low) / high > WhiteTintLimit || high >= Blown : high - low > BlackTintLimit;
        float target = white ? WhiteTarget : BlackTarget;

        LevelPoint point;
        if (coloured) point = new LevelPoint(luma, luma, luma, target, target, target);
        else
        {
            var gain = ToneMath.WhiteBalanceGain(a.Temperature, a.Tint);
            point = new LevelPoint(sample.X, sample.Y, sample.Z, Before(gain.X), Before(gain.Y), Before(gain.Z));
        }
        var points = a.Points ?? new LevelPoints();
        return (a with { Points = white ? points with { White = point } : points with { Black = point } },
            coloured ? PickOutcome.BrightnessOnly : PickOutcome.Applied);

        float Before(float g) => ToneMath.LinearToSrgb(ToneMath.Unshoulder(ToneMath.SrgbToLinear(target), g) / g);
    }
}
