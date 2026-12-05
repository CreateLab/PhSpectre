using System.Text.Json.Serialization;
using PhSpectre.Rendering;

namespace PhSpectre.Masking;

public sealed record LocalAdjust
{
    public float Exposure { get; init; }
    public float Contrast { get; init; }
    public float Highlights { get; init; }
    public float Shadows { get; init; }
    public float Whites { get; init; }
    public float Blacks { get; init; }
    public float Temperature { get; init; }
    public float Tint { get; init; }
    public float Saturation { get; init; }
    public float Vibrance { get; init; }
    public float Sharpness { get; init; }
    public float Clarity { get; init; }

    public bool IsNeutral => Normalized() == new LocalAdjust();

    public LocalAdjust Normalized()
    {
        var a = ToPhotoAdjustRaw().Normalized();
        return new LocalAdjust
        {
            Exposure = a.Exposure, Contrast = a.Contrast, Highlights = a.Highlights, Shadows = a.Shadows, Whites = a.Whites,
            Blacks = a.Blacks, Temperature = a.Temperature, Tint = a.Tint, Saturation = a.Saturation, Vibrance = a.Vibrance,
            Sharpness = a.Sharpness, Clarity = a.Clarity
        };
    }

    public PhotoAdjust ToPhotoAdjust() => ToPhotoAdjustRaw().Normalized();

    private PhotoAdjust ToPhotoAdjustRaw() => new()
    {
        Exposure = Exposure, Contrast = Contrast, Highlights = Highlights, Shadows = Shadows, Whites = Whites, Blacks = Blacks,
        Temperature = Temperature, Tint = Tint, Saturation = Saturation, Vibrance = Vibrance, Sharpness = Sharpness, Clarity = Clarity
    };
}

public sealed record PhotoMask
{
    public const int MaxComponents = 16;

    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    public bool Enabled { get; init; } = true;
    public bool Invert { get; init; }
    public IReadOnlyList<MaskComponent> Components { get; init; } = [];
    public LocalAdjust Adjust { get; init; } = new();
    public float Amount { get; init; } = 1f;
    public float Softness { get; init; }

    public bool IsActive => Enabled && Amount > 0f && Components.Count > 0 && !Adjust.IsNeutral;

    public PhotoMask Normalized()
    {
        var components = Components.Take(MaxComponents).Select(c => c.Normalized()).ToArray();
        if (components.Length > 0 && components[0].Op != MaskOp.Add) components[0] = components[0] with { Op = MaskOp.Add };
        return this with
        {
            Name = Name ?? "",
            Components = components,
            Adjust = (Adjust ?? new LocalAdjust()).Normalized(),
            Amount = float.IsFinite(Amount) ? Math.Clamp(Amount, 0f, 1f) : 1f,
            Softness = float.IsFinite(Softness) ? Math.Clamp(Softness, 0f, 100f) : 0f
        };
    }

    public bool SameShape(PhotoMask other) => Invert == other.Invert && Softness == other.Softness
        && (ReferenceEquals(Components, other.Components) || Components.SequenceEqual(other.Components));

    public bool Equals(PhotoMask? other) => other != null && Id == other.Id && Name == other.Name && Enabled == other.Enabled
        && Amount == other.Amount && Adjust == other.Adjust && SameShape(other);

    public override int GetHashCode() => HashCode.Combine(Id, Name, Enabled, Invert, Amount, Adjust, Components.Count);
}

[JsonConverter(typeof(MaskSetConverter))]
public sealed record MaskSet(IReadOnlyList<PhotoMask> Items)
{
    public const int MaxMasks = 8;

    public bool HasActive => Items.Any(m => m.IsActive);

    public static MaskSet? Normalize(MaskSet? set) => set == null || set.Items.Count == 0
        ? null
        : new MaskSet(set.Items.Take(MaxMasks).Select(m => m.Normalized()).ToArray());

    public bool Equals(MaskSet? other) => other != null && (ReferenceEquals(Items, other.Items) || Items.SequenceEqual(other.Items));

    public override int GetHashCode() => HashCode.Combine(Items.Count, Items.Count > 0 ? Items[0] : null);
}
