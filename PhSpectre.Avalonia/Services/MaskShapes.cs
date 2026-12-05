using System;
using System.Collections.Generic;
using System.Linq;
using PhSpectre.Masking;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.Services;

// Shapes are described in the visible frame: x/y across 0..1 from its top-left corner, radii as a share of its short side.
internal static class MaskShapes
{
    private const int PositionDigits = 3, AngleDigits = 1;

    public static readonly string[] Radial = ["x", "y", "radius", "radius_x", "radius_y", "angle", "feather"];
    public static readonly string[] Linear = ["x0", "y0", "x1", "y1"];
    public static readonly string[] Area = ["left", "top", "right", "bottom"];

    public static string[]? KeysOf(MaskComponent? component) => component switch
    {
        RadialComponent => Radial,
        LinearComponent => Linear,
        AreaComponent => Area,
        _ => null
    };

    public static IReadOnlyDictionary<string, double> Checked(MaskComponent? component, IReadOnlyDictionary<string, double> shape)
    {
        var allowed = KeysOf(component) ?? throw new InvalidOperationException("Only radial, linear and area masks have a shape.");
        var given = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in shape)
        {
            if (!allowed.Contains(key, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unknown shape key '{key}'. Known: {string.Join(", ", allowed)}.");
            if (!double.IsFinite(value)) throw new InvalidOperationException($"'{key}' must be a finite number.");
            given[key] = value;
        }
        return given;
    }

    public static MaskComponent Moved(MaskComponent component, IReadOnlyDictionary<string, double> given, GeometryMap map, float scale)
    {
        double w = map.Width, h = map.Height;
        double? Has(string key) => given.TryGetValue(key, out var v) ? v : null;

        (float U, float V) Place(string kx, string ky, double u, double v)
        {
            var (cx, cy) = map.ToOutput(u, v);
            var (nu, nv) = map.ToSource((Has(kx) ?? cx / w) * w, (Has(ky) ?? cy / h) * h);
            return ((float)nu, (float)nv);
        }

        switch (component)
        {
            case RadialComponent r:
                var c = Place("x", "y", r.Cx, r.Cy);
                float rx = r.Rx, ry = r.Ry;
                if (Has("radius") is { } both) rx = ry = (float)(both * scale);
                if (Has("radius_x") is { } sx) rx = (float)(sx * scale);
                if (Has("radius_y") is { } sy) ry = (float)(sy * scale);
                return r with
                {
                    Cx = c.U, Cy = c.V, Rx = rx, Ry = ry,
                    Angle = Has("angle") is { } angle ? (float)angle : r.Angle,
                    Feather = Has("feather") is { } feather ? (float)feather : r.Feather
                };
            case LinearComponent l:
                var p0 = Place("x0", "y0", l.X0, l.Y0);
                var p1 = Place("x1", "y1", l.X1, l.Y1);
                return l with { X0 = p0.U, Y0 = p0.V, X1 = p1.U, Y1 = p1.V };
            case AreaComponent a:
                var tl = Place("left", "top", a.Left, a.Top);
                var br = Place("right", "bottom", a.Right, a.Bottom);
                return a with { Left = tl.U, Top = tl.V, Right = br.U, Bottom = br.V };
            default:
                return component;
        }
    }

    public static IReadOnlyDictionary<string, double>? Describe(MaskComponent? component, GeometryMap map, float scale)
    {
        if (scale <= 0) return null;
        double w = map.Width, h = map.Height;
        (double X, double Y) At(double u, double v)
        {
            var (x, y) = map.ToOutput(u, v);
            return (Math.Round(x / w, PositionDigits), Math.Round(y / h, PositionDigits));
        }
        switch (component)
        {
            case RadialComponent r:
                var c = At(r.Cx, r.Cy);
                return new Dictionary<string, double>
                {
                    ["x"] = c.X, ["y"] = c.Y, ["radius_x"] = Math.Round(r.Rx / scale, PositionDigits), ["radius_y"] = Math.Round(r.Ry / scale, PositionDigits),
                    ["angle"] = Math.Round(r.Angle, AngleDigits), ["feather"] = Math.Round(r.Feather, AngleDigits)
                };
            case LinearComponent l:
                var p0 = At(l.X0, l.Y0);
                var p1 = At(l.X1, l.Y1);
                return new Dictionary<string, double> { ["x0"] = p0.X, ["y0"] = p0.Y, ["x1"] = p1.X, ["y1"] = p1.Y };
            case AreaComponent a:
                var tl = At(a.Left, a.Top);
                var br = At(a.Right, a.Bottom);
                return new Dictionary<string, double> { ["left"] = tl.X, ["top"] = tl.Y, ["right"] = br.X, ["bottom"] = br.Y };
            default:
                return null;
        }
    }
}
