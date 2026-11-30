namespace PhSpectre.Masking;

public enum MaskHandle { None, Move, Width, Height, Rotate, Start, End, TopLeft, TopRight, BottomLeft, BottomRight }

// Everything here is in source coordinates (0..1); w and h are the size of the photo.
public static class MaskHandles
{
    private const double RotateReach = 0.07;
    private const int EllipsePoints = 72;

    public static IReadOnlyList<(MaskHandle Handle, double U, double V)> Points(MaskComponent component, int w, int h)
    {
        switch (component)
        {
            case RadialComponent r:
                return
                [
                    (MaskHandle.Move, r.Cx, r.Cy), Place(MaskHandle.Width, r, w, h, r.Rx, 0), Place(MaskHandle.Height, r, w, h, 0, r.Ry),
                    Place(MaskHandle.Rotate, r, w, h, 0, -(r.Ry + RotateReach))
                ];
            case LinearComponent l:
                return [(MaskHandle.Start, l.X0, l.Y0), (MaskHandle.End, l.X1, l.Y1), (MaskHandle.Move, (l.X0 + l.X1) / 2, (l.Y0 + l.Y1) / 2)];
            case AreaComponent a:
                return
                [
                    (MaskHandle.TopLeft, a.Left, a.Top), (MaskHandle.TopRight, a.Right, a.Top),
                    (MaskHandle.BottomLeft, a.Left, a.Bottom), (MaskHandle.BottomRight, a.Right, a.Bottom)
                ];
            default:
                return [];
        }
    }

    public static MaskHandle Hit(MaskComponent component, int w, int h, Func<double, double, (double X, double Y)> toScreen,
        Func<double, double, (double U, double V)> toSource, double x, double y, double radius)
    {
        var hit = MaskHandle.None;
        double best = radius * radius;
        foreach (var (handle, u, v) in Points(component, w, h))
        {
            var (px, py) = toScreen(u, v);
            double square = (px - x) * (px - x) + (py - y) * (py - y);
            if (square <= best) (hit, best) = (handle, square);
        }
        if (hit != MaskHandle.None) return hit;

        var (su, sv) = toSource(x, y);
        switch (component)
        {
            case RadialComponent r:
                var (a, b) = Local(r, w, h, su, sv);
                return a * a / (r.Rx * r.Rx) + b * b / (r.Ry * r.Ry) <= 1 ? MaskHandle.Move : MaskHandle.None;
            case LinearComponent l:
                var (x0, y0) = toScreen(l.X0, l.Y0);
                var (x1, y1) = toScreen(l.X1, l.Y1);
                double dx = x1 - x0, dy = y1 - y0, length = dx * dx + dy * dy;
                double t = length > 0 ? Math.Clamp(((x - x0) * dx + (y - y0) * dy) / length, 0, 1) : 0;
                double ex = x - x0 - dx * t, ey = y - y0 - dy * t;
                return ex * ex + ey * ey <= radius * radius ? MaskHandle.Move : MaskHandle.None;
            case AreaComponent area:
                return su >= area.Left && su <= area.Right && sv >= area.Top && sv <= area.Bottom ? MaskHandle.Move : MaskHandle.None;
            default:
                return MaskHandle.None;
        }
    }

    public static MaskComponent Drag(MaskComponent start, MaskHandle handle, int w, int h, (double U, double V) from, (double U, double V) to)
    {
        float du = (float)(to.U - from.U), dv = (float)(to.V - from.V);
        MaskComponent moved = (start, handle) switch
        {
            (RadialComponent r, MaskHandle.Move) => r with { Cx = r.Cx + du, Cy = r.Cy + dv },
            (RadialComponent r, MaskHandle.Width) => r with { Rx = (float)Math.Abs(Local(r, w, h, to.U, to.V).A) },
            (RadialComponent r, MaskHandle.Height) => r with { Ry = (float)Math.Abs(Local(r, w, h, to.U, to.V).B) },
            (RadialComponent r, MaskHandle.Rotate) => r with
            {
                Angle = (float)(Math.Atan2((to.U - r.Cx) * Across(w, h), -(to.V - r.Cy) * Down(w, h)) * 180 / Math.PI)
            },
            (LinearComponent l, MaskHandle.Move) => l with { X0 = l.X0 + du, Y0 = l.Y0 + dv, X1 = l.X1 + du, Y1 = l.Y1 + dv },
            (LinearComponent l, MaskHandle.Start) => l with { X0 = l.X0 + du, Y0 = l.Y0 + dv },
            (LinearComponent l, MaskHandle.End) => l with { X1 = l.X1 + du, Y1 = l.Y1 + dv },
            (AreaComponent a, MaskHandle.Move) => Shift(a, du, dv),
            (AreaComponent a, MaskHandle.TopLeft) => a with { Left = a.Left + du, Top = a.Top + dv },
            (AreaComponent a, MaskHandle.TopRight) => a with { Right = a.Right + du, Top = a.Top + dv },
            (AreaComponent a, MaskHandle.BottomLeft) => a with { Left = a.Left + du, Bottom = a.Bottom + dv },
            (AreaComponent a, MaskHandle.BottomRight) => a with { Right = a.Right + du, Bottom = a.Bottom + dv },
            _ => start
        };
        return moved.Normalized();

        static AreaComponent Shift(AreaComponent a, float du, float dv)
        {
            du = Math.Clamp(du, -a.Left, 1 - a.Right);
            dv = Math.Clamp(dv, -a.Top, 1 - a.Bottom);
            return a with { Left = a.Left + du, Right = a.Right + du, Top = a.Top + dv, Bottom = a.Bottom + dv };
        }
    }

    public static IReadOnlyList<IReadOnlyList<(double U, double V)>> Outlines(MaskComponent component, int w, int h)
    {
        switch (component)
        {
            case RadialComponent r:
                var outlines = new List<IReadOnlyList<(double, double)>> { Ellipse(r, w, h, 1) };
                if (r.Feather is > 0 and < 100) outlines.Add(Ellipse(r, w, h, 1 - r.Feather / 100.0));
                return outlines;
            case LinearComponent l:
                double dx = (l.X1 - l.X0) * Across(w, h), dy = (l.Y1 - l.Y0) * Down(w, h), length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1e-6) return [];
                double nu = -dy / length / Across(w, h), nv = dx / length / Down(w, h);
                return
                [
                    [(l.X0 - nu, l.Y0 - nv), (l.X0 + nu, l.Y0 + nv)], [(l.X1 - nu, l.Y1 - nv), (l.X1 + nu, l.Y1 + nv)],
                    [(l.X0, l.Y0), (l.X1, l.Y1)]
                ];
            case AreaComponent a:
                return [[(a.Left, a.Top), (a.Right, a.Top), (a.Right, a.Bottom), (a.Left, a.Bottom), (a.Left, a.Top)]];
            default:
                return [];
        }
    }

    private static double Across(int w, int h) => (double)w / Math.Max(w, h);

    private static double Down(int w, int h) => (double)h / Math.Max(w, h);

    private static (double A, double B) Local(RadialComponent r, int w, int h, double u, double v)
    {
        double angle = r.Angle * Math.PI / 180, cos = Math.Cos(angle), sin = Math.Sin(angle);
        double x = (u - r.Cx) * Across(w, h), y = (v - r.Cy) * Down(w, h);
        return (x * cos + y * sin, y * cos - x * sin);
    }

    private static (MaskHandle, double, double) Place(MaskHandle handle, RadialComponent r, int w, int h, double a, double b)
    {
        var (u, v) = Source(r, w, h, a, b);
        return (handle, u, v);
    }

    private static (double, double) Source(RadialComponent r, int w, int h, double a, double b)
    {
        double angle = r.Angle * Math.PI / 180, cos = Math.Cos(angle), sin = Math.Sin(angle);
        return (r.Cx + (a * cos - b * sin) / Across(w, h), r.Cy + (a * sin + b * cos) / Down(w, h));
    }

    private static IReadOnlyList<(double, double)> Ellipse(RadialComponent r, int w, int h, double scale) =>
        Enumerable.Range(0, EllipsePoints + 1).Select(i =>
        {
            double t = i * 2 * Math.PI / EllipsePoints;
            return Source(r, w, h, r.Rx * scale * Math.Cos(t), r.Ry * scale * Math.Sin(t));
        }).ToArray();
}
