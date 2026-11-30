namespace PhSpectre.Masking;

public enum MaskOp { Add, Subtract, Intersect }

[Flags]
public enum PersonParts { None = 0, FaceSkin = 1, BodySkin = 2, Hair = 4, Clothes = 8, Others = 16, All = 31 }

[Flags]
public enum SkinParts { None = 0, Face = 1, Body = 2, Both = 3 }

public abstract record MaskComponent
{
    public MaskOp Op { get; init; }
    public bool Invert { get; init; }

    public MaskComponent Normalized() => Clean() with { Op = Enum.IsDefined(Op) ? Op : MaskOp.Add };

    private protected virtual MaskComponent Clean() => this;

    private protected static float Number(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

public sealed record PersonComponent : MaskComponent
{
    public PersonParts Parts { get; init; } = PersonParts.All;

    private protected override MaskComponent Clean() => this with { Parts = Parts & PersonParts.All };
}

public sealed record SkinComponent : MaskComponent
{
    public SkinParts Parts { get; init; } = SkinParts.Both;

    private protected override MaskComponent Clean() => this with { Parts = Parts & SkinParts.Both };
}

public sealed record SubjectComponent : MaskComponent;

public sealed record AreaComponent : MaskComponent
{
    public const float MinSide = 0.02f;

    public float Left { get; init; } = 0.25f;
    public float Top { get; init; } = 0.25f;
    public float Right { get; init; } = 0.75f;
    public float Bottom { get; init; } = 0.75f;

    private protected override MaskComponent Clean()
    {
        float left = Number(Left, 0, 1, 0.25f), right = Number(Right, 0, 1, 0.75f);
        float top = Number(Top, 0, 1, 0.25f), bottom = Number(Bottom, 0, 1, 0.75f);
        (left, right) = Span(left, right);
        (top, bottom) = Span(top, bottom);
        return this with { Left = left, Top = top, Right = right, Bottom = bottom };

        static (float, float) Span(float a, float b)
        {
            float from = Math.Min(a, b), to = Math.Max(a, b);
            if (to - from >= MinSide) return (from, to);
            from = Math.Min(from, 1 - MinSide);
            return (from, from + MinSide);
        }
    }
}

public sealed record RadialComponent : MaskComponent
{
    public const float MinRadius = 0.005f;
    public const float MaxRadius = 2f;

    public float Cx { get; init; } = 0.5f;
    public float Cy { get; init; } = 0.5f;
    public float Rx { get; init; } = 0.25f;
    public float Ry { get; init; } = 0.25f;
    public float Angle { get; init; }
    public float Feather { get; init; } = 50f;

    private protected override MaskComponent Clean() => this with
    {
        Cx = Number(Cx, -1, 2, 0.5f), Cy = Number(Cy, -1, 2, 0.5f),
        Rx = Number(Rx, MinRadius, MaxRadius, 0.25f), Ry = Number(Ry, MinRadius, MaxRadius, 0.25f),
        Angle = float.IsFinite(Angle) ? Angle % 360f : 0f, Feather = Number(Feather, 0, 100, 50)
    };
}

public sealed record LinearComponent : MaskComponent
{
    public float X0 { get; init; } = 0.5f;
    public float Y0 { get; init; } = 0.25f;
    public float X1 { get; init; } = 0.5f;
    public float Y1 { get; init; } = 0.6f;

    private protected override MaskComponent Clean() => this with
    {
        X0 = Number(X0, -1, 2, 0.5f), Y0 = Number(Y0, -1, 2, 0.25f),
        X1 = Number(X1, -1, 2, 0.5f), Y1 = Number(Y1, -1, 2, 0.6f)
    };
}

public sealed record BrushComponent : MaskComponent
{
    public const int MaxStrokes = 500;

    public IReadOnlyList<BrushStroke> Strokes { get; init; } = [];

    private protected override MaskComponent Clean() => this with
    {
        Strokes = Strokes.Where(s => s.Points.Count > 0).Take(MaxStrokes).Select(s => s.Normalized()).ToArray()
    };

    public bool Equals(BrushComponent? other) =>
        other != null && base.Equals(other) && (ReferenceEquals(Strokes, other.Strokes) || Strokes.SequenceEqual(other.Strokes));

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Strokes.Count, Strokes.Count > 0 ? Strokes[^1] : null);
}

public sealed record BrushStroke(StrokePoints Points, float Size, float Feather, float Flow, bool Erase)
{
    public const float MinSize = 0.002f;
    public const float MaxSize = 0.5f;

    // Size is the dab diameter as a share of the photo's long side.
    public BrushStroke Normalized() => this with
    {
        Size = float.IsFinite(Size) ? Math.Clamp(Size, MinSize, MaxSize) : 0.05f,
        Feather = float.IsFinite(Feather) ? Math.Clamp(Feather, 0, 100) : 50,
        Flow = float.IsFinite(Flow) ? Math.Clamp(Flow, 0, 100) : 100
    };
}
