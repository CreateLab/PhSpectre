using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

public sealed record AutoColorResult(float Temperature, float Tint, float Vibrance, bool FromSkin);

public static class AutoColor
{
    private const int WorkSide = 400;
    private const float Blown = 250f / 255f, Murky = 0.08f;
    private const float MaxTemperature = 150f, MaxTint = 60f;
    private const float LeastSkin = 0.03f, SkinSeen = 0.5f, SkinSure = 0.6f;
    private const float Weakest = 0.25f, Strongest = 0.85f, CoolingShare = 0.75f, TintShare = 0.5f;
    private const float SkinHueFrom = 42f, SkinHueTo = 62f, SkinTemperatureReach = 30f, SkinTintReach = 40f;
    private const float Monochrome = 0.03f, Dull = 0.25f, DullSpan = 0.15f, MaxVibrance = 20f, MaxSkinVibrance = 10f;

    // Reads the framed part of the photo before any tone, so asking again gives the same answer.
    public static AutoColorResult Suggest(Image<Rgb24> photo, PhotoAdjust adjust, SkinMask? skin)
    {
        ArgumentNullException.ThrowIfNull(photo);
        ArgumentNullException.ThrowIfNull(adjust);
        var pixels = Read(photo, adjust.Normalized(), skin, out var skinMean, out float skinShare);
        float chroma = MeanChroma(pixels, Vector3.One);
        if (pixels.Count == 0 || chroma < Monochrome) return new AutoColorResult(0, 0, 0, false);

        var (temperature, tint) = FromFrame(pixels);
        bool people = skinShare >= LeastSkin;
        if (people) (temperature, tint) = FromSkin(skinMean, temperature, tint);
        temperature = MathF.Round(temperature);
        tint = MathF.Round(tint);

        float after = MeanChroma(pixels, ToneMath.WhiteBalanceGain(temperature, tint));
        float vibrance = Math.Clamp((Dull - after) / DullSpan, 0f, 1f) * (people ? MaxSkinVibrance : MaxVibrance);
        return new AutoColorResult(temperature, tint, MathF.Round(vibrance), people);
    }

    private static List<Vector3> Read(Image<Rgb24> photo, PhotoAdjust a, SkinMask? skin, out Vector3 skinMean, out float skinShare)
    {
        var map = GeometryMap.For(a, photo.Width, photo.Height);
        double step = Math.Max(1.0, (double)Math.Max(map.Width, map.Height) / WorkSide);
        var pixels = new List<Vector3>();
        var sum = Vector3.Zero;
        int covered = 0, measured = 0, seen = 0;
        for (double y = step / 2; y < map.Height; y += step)
        for (double x = step / 2; x < map.Width; x += step)
        {
            var (mu, mv) = map.ToSource(x, y);
            var (u, v) = map.Lens.ToSource(mu, mv);
            if (u < 0 || u >= 1 || v < 0 || v >= 1) continue;
            var p = photo.Frames.RootFrame.DangerousGetPixelRowMemory((int)(v * photo.Height)).Span[(int)(u * photo.Width)];
            var c = new Vector3(p.R, p.G, p.B) / 255f;
            seen++;
            float skinned = skin?.At(u, v) ?? 0f;
            if (skinned >= SkinSeen) covered++;
            if (Math.Max(c.X, Math.Max(c.Y, c.Z)) >= Blown || ToneMath.Luma(c) < Murky) continue;
            if (a.Points is { } points) c = new Vector3(points.Map(c.X, 0), points.Map(c.Y, 1), points.Map(c.Z, 2));
            var linear = new Vector3(ToneMath.SrgbToLinear(c.X), ToneMath.SrgbToLinear(c.Y), ToneMath.SrgbToLinear(c.Z));
            pixels.Add(linear);
            if (skinned >= SkinSure) { sum += linear; measured++; }
        }
        skinMean = measured > 0 ? sum / measured : Vector3.Zero;
        skinShare = seen > 0 && measured > 0 ? (float)covered / seen : 0f;
        return pixels;
    }

    private static (float Temperature, float Tint) FromFrame(List<Vector3> pixels)
    {
        var powers = Vector3.Zero;
        foreach (var c in pixels) powers += Sixth(c);
        powers /= pixels.Count;
        var (shades, _) = PointPick.Neutralizing(new Vector3(MathF.Pow(powers.X, 1f / 6), MathF.Pow(powers.Y, 1f / 6), MathF.Pow(powers.Z, 1f / 6)));

        var (first, firstCount) = Greys(pixels, null);
        var (grey, count) = firstCount > 0 ? Greys(pixels, first) : (first, 0);
        float sure = ToneMath.Smooth(0.02f, 0.2f, (float)count / pixels.Count);
        var (warm, green) = count > 0 ? PointPick.Neutralizing(grey) : (0f, 0f);
        float temperature = (sure * warm + (1f - sure) * shades) * float.Lerp(Weakest, Strongest, sure);
        if (temperature < 0f) temperature *= CoolingShare;
        return (Math.Clamp(temperature, -MaxTemperature, MaxTemperature), Math.Clamp(green * TintShare * sure, -MaxTint, MaxTint));

        static Vector3 Sixth(Vector3 c)
        {
            var square = c * c;
            return square * square * square;
        }
    }

    private static (Vector3 Mean, int Count) Greys(List<Vector3> pixels, Vector3? around)
    {
        var (centreWarm, centreGreen) = around is { } m ? Cast(m) : (0f, 0f);
        float warmReach = around == null ? 1.3f : 0.5f, greenReach = around == null ? 0.35f : 0.2f;
        var sum = Vector3.Zero;
        int count = 0;
        foreach (var c in pixels)
        {
            var (warm, green) = Cast(c);
            if (Math.Abs(warm - centreWarm) > warmReach || Math.Abs(green - centreGreen) > greenReach) continue;
            sum += c;
            count++;
        }
        return (count > 0 ? sum / count : Vector3.Zero, count);

        static (float Warm, float Green) Cast(Vector3 c)
        {
            float r = MathF.Log2(Math.Max(c.X, 1e-4f)), g = MathF.Log2(Math.Max(c.Y, 1e-4f)), b = MathF.Log2(Math.Max(c.Z, 1e-4f));
            return (r - b, g - (r + b) / 2f);
        }
    }

    private static (float Temperature, float Tint) FromSkin(Vector3 skin, float temperature, float tint)
    {
        var best = (Temperature: temperature, Tint: tint);
        float least = Cost(temperature, tint);
        for (float t = Math.Max(-MaxTemperature, temperature - SkinTemperatureReach); t <= Math.Min(MaxTemperature, temperature + SkinTemperatureReach); t += 2)
        for (float g = Math.Max(-MaxTint, tint - SkinTintReach); g <= Math.Min(MaxTint, tint + SkinTintReach); g += 2)
        {
            float cost = Cost(t, g);
            if (cost < least) (least, best) = (cost, (t, g));
        }
        return best;

        float Cost(float t, float g)
        {
            float hue = Hue(skin * ToneMath.WhiteBalanceGain(t, g));
            float off = Math.Max(0f, Math.Max(SkinHueFrom - hue, hue - SkinHueTo)) / 3f;
            float dt = (t - temperature) / 50f, dg = (g - tint) / 25f;
            return off * off + dt * dt + dg * dg;
        }
    }

    internal static float Hue(Vector3 c)
    {
        float x = F((0.4124f * c.X + 0.3576f * c.Y + 0.1805f * c.Z) / 0.9505f);
        float y = F(0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z);
        float z = F((0.0193f * c.X + 0.1192f * c.Y + 0.9505f * c.Z) / 1.089f);
        return MathF.Atan2(200f * (y - z), 500f * (x - y)) * 180f / MathF.PI;

        static float F(float v) => v > 0.008856f ? MathF.Cbrt(v) : 7.787f * v + 16f / 116f;
    }

    private static float MeanChroma(List<Vector3> pixels, Vector3 gain)
    {
        if (pixels.Count == 0) return 0f;
        float sum = 0f;
        foreach (var p in pixels)
        {
            var c = p * gain;
            float r = ToneMath.Encode(c.X), g = ToneMath.Encode(c.Y), b = ToneMath.Encode(c.Z);
            float high = Math.Max(r, Math.Max(g, b));
            if (high > 0f) sum += (high - Math.Min(r, Math.Min(g, b))) / high;
        }
        return sum / pixels.Count;
    }
}
