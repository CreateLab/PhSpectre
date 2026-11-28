using System;
using System.Collections.Generic;
using System.Linq;
using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Data;
using global::Avalonia.Input;
using global::Avalonia.Media;
using PhSpectre.ColorGrading;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.Views;

// A tone curve to edit with a finger or a mouse: drag a point, tap the empty field to add one, double tap a point to
// remove it. The two end points only move up and down.
public sealed class CurveEditor : Control
{
    private const double Reach = 26; // how close a touch must be to take a point
    private const double Pad = 10;
    private const float MinGap = 4f;

    public static readonly StyledProperty<IReadOnlyList<CurvePoint>?> PointsProperty =
        AvaloniaProperty.Register<CurveEditor, IReadOnlyList<CurvePoint>?>(nameof(Points), defaultBindingMode: BindingMode.TwoWay);
    // 0 all channels, 1 red, 2 green, 3 blue: only the colour of the line.
    public static readonly StyledProperty<int> ChannelProperty = AvaloniaProperty.Register<CurveEditor, int>(nameof(Channel));

    public IReadOnlyList<CurvePoint>? Points { get => GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public int Channel { get => GetValue(ChannelProperty); set => SetValue(ChannelProperty, value); }

    private int _held = -1;

    static CurveEditor() => AffectsRender<CurveEditor>(PointsProperty, ChannelProperty);

    // Square, as wide as the panel allows.
    protected override Size MeasureOverride(Size available)
    {
        double side = double.IsFinite(available.Width) ? Math.Min(available.Width, 320) : 280;
        return new Size(side, side);
    }

    private double Side => Math.Max(1, Math.Min(Bounds.Width, Bounds.Height) - 2 * Pad);
    private Point ToScreen(float x, float y) => new(Pad + x / 255.0 * Side, Pad + (1 - y / 255.0) * Side);
    private CurvePoint FromScreen(Point p) => new(
        (float)Math.Clamp((p.X - Pad) / Side * 255, 0, 255), (float)Math.Clamp((1 - (p.Y - Pad) / Side) * 255, 0, 255));

    private List<CurvePoint> Current() => Points is { Count: >= 2 } p ? p.ToList() : [new(0, 0), new(255, 255)];

    public override void Render(DrawingContext context)
    {
        var field = new Rect(Pad, Pad, Side, Side);
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(24, 24, 26)), new Rect(0, 0, Side + 2 * Pad, Side + 2 * Pad), 8);
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)));
        for (int i = 0; i <= 4; i++)
        {
            double at = i * Side / 4;
            context.DrawLine(grid, new Point(field.X + at, field.Y), new Point(field.X + at, field.Bottom));
            context.DrawLine(grid, new Point(field.X, field.Y + at), new Point(field.Right, field.Y + at));
        }
        context.DrawLine(grid, field.BottomLeft, field.TopRight);

        var points = Current();
        var colour = Channel switch { 1 => Color.FromRgb(255, 90, 90), 2 => Color.FromRgb(90, 220, 110), 3 => Color.FromRgb(90, 150, 255), _ => Colors.White };
        // The same curve the engine applies.
        var table = LrPresetApplier.CurveTable(points.Select(p => (p.X, p.Y)).ToArray());
        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(ToScreen(0, table[0] * 255f), false);
            for (int x = 1; x < 256; x++) g.LineTo(ToScreen(x, table[x] * 255f));
            g.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(new SolidColorBrush(colour), 2), line);
        foreach (var p in points)
            context.DrawEllipse(new SolidColorBrush(Color.FromRgb(24, 24, 26)), new Pen(new SolidColorBrush(colour), 2), ToScreen(p.X, p.Y), 7, 7);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var at = e.GetPosition(this);
        var points = Current();
        int nearest = Enumerable.Range(0, points.Count).MinBy(i => Distance(ToScreen(points[i].X, points[i].Y), at));
        if (Distance(ToScreen(points[nearest].X, points[nearest].Y), at) <= Reach)
        {
            if (e.ClickCount >= 2 && nearest > 0 && nearest < points.Count - 1)
            {
                points.RemoveAt(nearest);
                SetCurrentValue(PointsProperty, points);
                _held = -1;
            }
            else _held = nearest;
        }
        else if (points.Count < ColorMix.MaxPoints)
        {
            var added = FromScreen(at);
            int index = points.FindIndex(p => p.X > added.X);
            if (index > 0 && added.X - points[index - 1].X >= MinGap && points[index].X - added.X >= MinGap)
            {
                points.Insert(index, added);
                SetCurrentValue(PointsProperty, points);
                _held = index;
            }
        }
        // The drag belongs to the curve, not to the scrolling panel around it.
        e.PreventGestureRecognition();
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var points = Current();
        if (_held < 0 || _held >= points.Count) return;
        var to = FromScreen(e.GetPosition(this));
        float x = _held == 0 ? 0f : _held == points.Count - 1 ? 255f
            : Math.Clamp(to.X, points[_held - 1].X + MinGap, Math.Max(points[_held - 1].X + MinGap, points[_held + 1].X - MinGap));
        var moved = new CurvePoint(x, to.Y);
        if (moved == points[_held]) return;
        points[_held] = moved;
        SetCurrentValue(PointsProperty, points);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _held = -1;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _held = -1;
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
