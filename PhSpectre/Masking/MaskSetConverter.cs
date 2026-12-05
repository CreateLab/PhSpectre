using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhSpectre.Masking;

// Must never throw: one JsonException would discard every saved edit.
public sealed class MaskSetConverter : JsonConverter<MaskSet>
{
    public static Action<string>? Skipped { get; set; }

    public override MaskSet? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
        var masks = new List<PhotoMask>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object) masks.Add(ReadMask(item));
            else Skipped?.Invoke("A saved mask could not be read.");
        }
        return MaskSet.Normalize(new MaskSet(masks));
    }

    public override void Write(Utf8JsonWriter writer, MaskSet value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var mask in value.Items) WriteMask(writer, mask);
        writer.WriteEndArray();
    }

    private static PhotoMask ReadMask(JsonElement e)
    {
        var components = new List<MaskComponent>();
        if (e.TryGetProperty("components", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var item in list.EnumerateArray())
            {
                if (ReadComponent(item) is { } component) components.Add(component);
                else Skipped?.Invoke($"A saved mask component of type '{Text(item, "type")}' was skipped.");
            }
        var adjust = e.TryGetProperty("adjust", out var a) ? a : default;
        return new PhotoMask
        {
            Id = Guid.TryParse(Text(e, "id"), out var id) ? id : Guid.NewGuid(),
            Name = Text(e, "name"),
            Enabled = Flag(e, "enabled", true),
            Invert = Flag(e, "invert", false),
            Amount = Number(e, "amount", 1),
            Softness = Number(e, "softness"),
            Components = components,
            Adjust = new LocalAdjust
            {
                Exposure = Number(adjust, "exposure"), Contrast = Number(adjust, "contrast"),
                Highlights = Number(adjust, "highlights"), Shadows = Number(adjust, "shadows"),
                Whites = Number(adjust, "whites"), Blacks = Number(adjust, "blacks"),
                Temperature = Number(adjust, "temperature"), Tint = Number(adjust, "tint"),
                Saturation = Number(adjust, "saturation"), Vibrance = Number(adjust, "vibrance"),
                Sharpness = Number(adjust, "sharpness"), Clarity = Number(adjust, "clarity")
            }
        };
    }

    private static MaskComponent? ReadComponent(JsonElement e)
    {
        MaskComponent? component = Text(e, "type") switch
        {
            "person" => new PersonComponent { Parts = (PersonParts)Whole(e, "parts", (int)PersonParts.All) },
            "skin" => new SkinComponent { Parts = (SkinParts)Whole(e, "parts", (int)SkinParts.Both) },
            "subject" => new SubjectComponent(),
            "area" => new AreaComponent
            {
                Left = Number(e, "left", 0.25f), Top = Number(e, "top", 0.25f),
                Right = Number(e, "right", 0.75f), Bottom = Number(e, "bottom", 0.75f)
            },
            "radial" => new RadialComponent
            {
                Cx = Number(e, "cx", 0.5f), Cy = Number(e, "cy", 0.5f), Rx = Number(e, "rx", 0.25f), Ry = Number(e, "ry", 0.25f),
                Angle = Number(e, "angle"), Feather = Number(e, "feather", 50)
            },
            "linear" => new LinearComponent
            {
                X0 = Number(e, "x0", 0.5f), Y0 = Number(e, "y0", 0.25f), X1 = Number(e, "x1", 0.5f), Y1 = Number(e, "y1", 0.6f)
            },
            "brush" => new BrushComponent { Strokes = ReadStrokes(e) },
            _ => null
        };
        if (component == null) return null;
        var op = Text(e, "op") switch { "subtract" => MaskOp.Subtract, "intersect" => MaskOp.Intersect, _ => MaskOp.Add };
        return component with { Op = op, Invert = Flag(e, "invert", false) };
    }

    private static List<BrushStroke> ReadStrokes(JsonElement e)
    {
        var strokes = new List<BrushStroke>();
        if (!e.TryGetProperty("strokes", out var list) || list.ValueKind != JsonValueKind.Array) return strokes;
        foreach (var item in list.EnumerateArray())
        {
            if (StrokePoints.FromBase64(Text(item, "points")) is { } points)
                strokes.Add(new BrushStroke(points, Number(item, "size", 0.05f), Number(item, "feather", 50),
                    Number(item, "flow", 100), Flag(item, "erase", false)));
            else Skipped?.Invoke("A saved brush stroke could not be read.");
        }
        return strokes;
    }

    private static void WriteMask(Utf8JsonWriter w, PhotoMask mask)
    {
        w.WriteStartObject();
        w.WriteString("id", mask.Id);
        w.WriteString("name", mask.Name);
        w.WriteBoolean("enabled", mask.Enabled);
        w.WriteBoolean("invert", mask.Invert);
        w.WriteNumber("amount", mask.Amount);
        if (mask.Softness != 0f) w.WriteNumber("softness", mask.Softness);
        w.WriteStartObject("adjust");
        var a = mask.Adjust;
        foreach (var (name, value) in new[]
                 {
                     ("exposure", a.Exposure), ("contrast", a.Contrast), ("highlights", a.Highlights), ("shadows", a.Shadows),
                     ("whites", a.Whites), ("blacks", a.Blacks), ("temperature", a.Temperature), ("tint", a.Tint),
                     ("saturation", a.Saturation), ("vibrance", a.Vibrance), ("sharpness", a.Sharpness), ("clarity", a.Clarity)
                 })
            if (value != 0f) w.WriteNumber(name, value);
        w.WriteEndObject();
        w.WriteStartArray("components");
        foreach (var component in mask.Components) WriteComponent(w, component);
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteComponent(Utf8JsonWriter w, MaskComponent component)
    {
        w.WriteStartObject();
        w.WriteString("type", component switch
        {
            PersonComponent => "person", SkinComponent => "skin", SubjectComponent => "subject", AreaComponent => "area",
            RadialComponent => "radial", LinearComponent => "linear", BrushComponent => "brush",
            _ => throw new NotSupportedException(component.GetType().Name)
        });
        w.WriteString("op", component.Op switch { MaskOp.Subtract => "subtract", MaskOp.Intersect => "intersect", _ => "add" });
        w.WriteBoolean("invert", component.Invert);
        switch (component)
        {
            case PersonComponent p: w.WriteNumber("parts", (int)p.Parts); break;
            case SkinComponent s: w.WriteNumber("parts", (int)s.Parts); break;
            case AreaComponent r:
                w.WriteNumber("left", r.Left); w.WriteNumber("top", r.Top);
                w.WriteNumber("right", r.Right); w.WriteNumber("bottom", r.Bottom);
                break;
            case RadialComponent r:
                w.WriteNumber("cx", r.Cx); w.WriteNumber("cy", r.Cy); w.WriteNumber("rx", r.Rx); w.WriteNumber("ry", r.Ry);
                w.WriteNumber("angle", r.Angle); w.WriteNumber("feather", r.Feather);
                break;
            case LinearComponent l:
                w.WriteNumber("x0", l.X0); w.WriteNumber("y0", l.Y0); w.WriteNumber("x1", l.X1); w.WriteNumber("y1", l.Y1);
                break;
            case BrushComponent b:
                w.WriteStartArray("strokes");
                foreach (var stroke in b.Strokes)
                {
                    w.WriteStartObject();
                    w.WriteString("points", stroke.Points.ToBase64());
                    w.WriteNumber("size", stroke.Size);
                    w.WriteNumber("feather", stroke.Feather);
                    w.WriteNumber("flow", stroke.Flow);
                    w.WriteBoolean("erase", stroke.Erase);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                break;
        }
        w.WriteEndObject();
    }

    private static bool Find(JsonElement e, string name, out JsonElement value)
    {
        value = default;
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out value);
    }

    private static string Text(JsonElement e, string name) =>
        Find(e, name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool Flag(JsonElement e, string name, bool fallback) =>
        Find(e, name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    private static float Number(JsonElement e, string name, float fallback = 0) =>
        Find(e, name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var n) ? n : fallback;

    private static int Whole(JsonElement e, string name, int fallback) =>
        Find(e, name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : fallback;
}
