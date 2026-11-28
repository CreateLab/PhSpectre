using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using PhSpectre.ColorGrading;

namespace PhSpectre.Rendering;

// A point of a tone curve, both axes 0..255.
public readonly record struct CurvePoint(float X, float Y);

// Hue, saturation and luminance of eight colour ranges, and the tone curves. Compared by content, so equal settings
// are equal in history and caches.
public sealed record ColorMix
{
    public const int Bands = 8;
    public const int MaxPoints = 16;
    public static readonly IReadOnlyList<string> BandNames = ["Red", "Orange", "Yellow", "Green", "Aqua", "Blue", "Purple", "Magenta"];
    public static readonly IReadOnlyList<string> CurveNames = ["Master", "Red", "Green", "Blue"];

    private static readonly float[] NoShift = new float[Bands];
    private static readonly CurvePoint[] Straight = [new(0, 0), new(255, 255)];
    private static ColorMix Untouched => new();

    // -100..100 per band, in the order of BandNames.
    public IReadOnlyList<float> Hue { get; init; } = NoShift;
    public IReadOnlyList<float> Saturation { get; init; } = NoShift;
    public IReadOnlyList<float> Luminance { get; init; } = NoShift;

    // Control points in order of X. Two points on the diagonal leave the picture as it is.
    public IReadOnlyList<CurvePoint> Master { get; init; } = Straight;
    public IReadOnlyList<CurvePoint> Red { get; init; } = Straight;
    public IReadOnlyList<CurvePoint> Green { get; init; } = Straight;
    public IReadOnlyList<CurvePoint> Blue { get; init; } = Straight;

    public IReadOnlyList<CurvePoint> Curve(int index) => index switch { 1 => Red, 2 => Green, 3 => Blue, _ => Master };

    public ColorMix WithCurve(int index, IReadOnlyList<CurvePoint> points) => index switch
    {
        1 => this with { Red = points },
        2 => this with { Green = points },
        3 => this with { Blue = points },
        _ => this with { Master = points },
    };

    // `channel`: 0 hue, 1 saturation, 2 luminance.
    public float Band(int channel, int band) => (channel switch { 1 => Saturation, 2 => Luminance, _ => Hue })[band];

    public ColorMix WithBand(int channel, int band, float value)
    {
        var list = (channel switch { 1 => Saturation, 2 => Luminance, _ => Hue }).ToArray();
        list[band] = Math.Clamp(value, -100f, 100f);
        return channel switch { 1 => this with { Saturation = list }, 2 => this with { Luminance = list }, _ => this with { Hue = list } };
    }

    [JsonIgnore] public bool HasBands => Hue.Concat(Saturation).Concat(Luminance).Any(v => v != 0f);
    [JsonIgnore] public bool HasCurves => Enumerable.Range(0, 4).Any(i => !IsStraight(Curve(i)));
    [JsonIgnore] public bool IsNeutral => !HasBands && !HasCurves;

    public static bool IsStraight(IReadOnlyList<CurvePoint> points) =>
        points.Count < 2 || (points[0].X <= 0f && points[^1].X >= 255f && points.All(p => MathF.Abs(p.X - p.Y) < 0.5f));

    // Values inside their ranges; null for untouched settings. A curve with points still on the diagonal is kept.
    public static ColorMix? Normalize(ColorMix? mix)
    {
        if (mix == null) return null;
        if (!mix.IsValid())
        {
            mix = new ColorMix
            {
                Hue = Shifts(mix.Hue), Saturation = Shifts(mix.Saturation), Luminance = Shifts(mix.Luminance),
                Master = Points(mix.Master), Red = Points(mix.Red), Green = Points(mix.Green), Blue = Points(mix.Blue),
            };
        }
        return mix.Equals(Untouched) ? null : mix;
    }

    private bool IsValid()
    {
        static bool Shift(IReadOnlyList<float>? l) => l is { Count: Bands } && l.All(v => v >= -100f && v <= 100f);
        static bool Curved(IReadOnlyList<CurvePoint>? l)
        {
            if (l is not { Count: >= 2 and <= MaxPoints }) return false;
            for (int i = 0; i < l.Count; i++)
                if (!(l[i].X >= 0f && l[i].X <= 255f && l[i].Y >= 0f && l[i].Y <= 255f) || (i > 0 && l[i].X <= l[i - 1].X)) return false;
            return true;
        }
        return Shift(Hue) && Shift(Saturation) && Shift(Luminance) && Curved(Master) && Curved(Red) && Curved(Green) && Curved(Blue);
    }

    private static float[] Shifts(IReadOnlyList<float>? values) => Enumerable.Range(0, Bands)
        .Select(i => values != null && i < values.Count && float.IsFinite(values[i]) ? Math.Clamp(values[i], -100f, 100f) : 0f).ToArray();

    private static CurvePoint[] Points(IReadOnlyList<CurvePoint>? points)
    {
        var sorted = (points ?? [])
            .Where(p => float.IsFinite(p.X) && float.IsFinite(p.Y))
            .Select(p => new CurvePoint(Math.Clamp(p.X, 0f, 255f), Math.Clamp(p.Y, 0f, 255f)))
            .OrderBy(p => p.X).DistinctBy(p => p.X).Take(MaxPoints).ToArray();
        return sorted.Length >= 2 ? sorted : Straight;
    }

    // Colour and curves as one lookup table, computed by the preset engine and kept with this value.
    private static readonly ConditionalWeakTable<ColorMix, CubeLut> Baked = new();

    internal CubeLut Lut => Baked.GetValue(this, static mix =>
    {
        var values = new Dictionary<string, float>();
        for (int i = 0; i < Bands; i++)
        {
            values["HueAdjustment" + BandNames[i]] = mix.Hue[i];
            values["SaturationAdjustment" + BandNames[i]] = mix.Saturation[i];
            values["LuminanceAdjustment" + BandNames[i]] = mix.Luminance[i];
        }
        var curves = new Dictionary<string, (float, float)[]>();
        for (int i = 0; i < 4; i++)
            if (!IsStraight(mix.Curve(i))) curves[CurveNames[i]] = mix.Curve(i).Select(p => (p.X, p.Y)).ToArray();
        return LrPresetApplier.Bake(LrPreset.FromSettings(values, curves));
    });

    public bool Equals(ColorMix? other) => other != null
        && Hue.SequenceEqual(other.Hue) && Saturation.SequenceEqual(other.Saturation) && Luminance.SequenceEqual(other.Luminance)
        && Master.SequenceEqual(other.Master) && Red.SequenceEqual(other.Red) && Green.SequenceEqual(other.Green) && Blue.SequenceEqual(other.Blue);

    public override int GetHashCode() => ToString().GetHashCode();

    // Content, not type names: previews use the text of a PhotoAdjust as a cache key.
    public override string ToString() => string.Join(';',
        new[] { Hue, Saturation, Luminance }.Select(l => string.Join(',', l))
            .Concat(new[] { Master, Red, Green, Blue }.Select(c => string.Join(',', c.Select(p => $"{p.X}:{p.Y}")))));
}
