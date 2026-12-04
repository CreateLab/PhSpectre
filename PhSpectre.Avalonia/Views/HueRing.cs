using System;
using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Data;
using global::Avalonia.Input;
using global::Avalonia.Media;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.Views;

public sealed class HueRing : Control
{
    private const double Pad = 8;
    private const double InnerShare = 0.52;
    private const double Floor = 0.14;

    public static readonly StyledProperty<HueSpectrum?> SpectrumProperty = AvaloniaProperty.Register<HueRing, HueSpectrum?>(nameof(Spectrum));
    public static readonly StyledProperty<double> CenterProperty =
        AvaloniaProperty.Register<HueRing, double>(nameof(Center), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<double> WidthDegreesProperty = AvaloniaProperty.Register<HueRing, double>(nameof(WidthDegrees), 30);
    public static readonly StyledProperty<double> HueShiftProperty = AvaloniaProperty.Register<HueRing, double>(nameof(HueShift));

    public HueSpectrum? Spectrum { get => GetValue(SpectrumProperty); set => SetValue(SpectrumProperty, value); }
    public double Center { get => GetValue(CenterProperty); set => SetValue(CenterProperty, value); }
    public double WidthDegrees { get => GetValue(WidthDegreesProperty); set => SetValue(WidthDegreesProperty, value); }
    public double HueShift { get => GetValue(HueShiftProperty); set => SetValue(HueShiftProperty, value); }

    private bool _dragging;

    static HueRing() => AffectsRender<HueRing>(SpectrumProperty, CenterProperty, WidthDegreesProperty, HueShiftProperty);

    protected override Size MeasureOverride(Size available)
    {
        double side = double.IsFinite(available.Width) ? Math.Min(available.Width, 280) : 260;
        return new Size(side, side);
    }

    private Point Middle => new(Bounds.Width / 2, Bounds.Height / 2);
    private double Outer => Math.Max(1, Math.Min(Bounds.Width, Bounds.Height) / 2 - Pad);

    private Point At(double degrees, double radius)
    {
        double a = degrees * Math.PI / 180;
        return new Point(Middle.X + radius * Math.Sin(a), Middle.Y - radius * Math.Cos(a));
    }

    private static Color Hue(double degrees, double saturation = 0.85, double value = 0.95, byte alpha = 255) =>
        new HsvColor(alpha / 255.0, (degrees % 360 + 360) % 360, saturation, value).ToRgb();

    public override void Render(DrawingContext context)
    {
        double outer = Outer, inner = outer * InnerShare, step = 360.0 / HueSpectrum.Bins;
        context.DrawEllipse(new SolidColorBrush(Color.FromRgb(24, 24, 26)), null, Middle, outer + Pad / 2, outer + Pad / 2);

        double peak = 0;
        if (Spectrum is { } s) foreach (var w in s.Weight) peak = Math.Max(peak, w);
        for (int i = 0; i < HueSpectrum.Bins; i++)
        {
            double from = i * step, to = from + step - 0.6;
            double share = peak > 0 ? Math.Sqrt(Spectrum!.Weight[i] / peak) : 0;
            Wedge(context, from, to, inner, inner + (outer - inner) * Floor, Hue(from + step / 2, 0.7, 0.55, 150));
            if (share > 0) Wedge(context, from, to, inner, inner + (outer - inner) * (Floor + (1 - Floor) * share), Hue(from + step / 2));
        }

        var edge = new Pen(Brushes.White, 2);
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            double from = Center - WidthDegrees, to = Center + WidthDegrees;
            g.BeginFigure(At(from, inner - 5), false);
            g.LineTo(At(from, outer + 3));
            g.EndFigure(false);
            g.BeginFigure(At(to, inner - 5), false);
            g.LineTo(At(to, outer + 3));
            g.EndFigure(false);
            g.BeginFigure(At(from, outer + 3), false);
            for (double a = from; a < to; a += 3) g.LineTo(At(a, outer + 3));
            g.LineTo(At(to, outer + 3));
            g.EndFigure(false);
        }
        context.DrawGeometry(null, edge, arc);
        context.DrawEllipse(new SolidColorBrush(Hue(Center)), new Pen(Brushes.White, 2), At(Center, outer + 3), 8, 8);

        double chip = inner * 0.55;
        var source = Hue(Center);
        var target = Hue(Center + HueShift);
        context.DrawEllipse(new SolidColorBrush(source), null, new Point(Middle.X - chip * 0.5, Middle.Y), chip, chip);
        context.DrawEllipse(new SolidColorBrush(target), new Pen(new SolidColorBrush(Color.FromRgb(24, 24, 26)), 2), new Point(Middle.X + chip * 0.5, Middle.Y), chip, chip);
    }

    private void Wedge(DrawingContext context, double from, double to, double r0, double r1, Color colour)
    {
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(At(from, r0), true);
            g.LineTo(At(from, r1));
            g.LineTo(At(to, r1));
            g.LineTo(At(to, r0));
            g.EndFigure(true);
        }
        context.DrawGeometry(new SolidColorBrush(colour), null, shape);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        Move(e.GetPosition(this));
        e.PreventGestureRecognition();
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        Move(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
    }

    private void Move(Point at)
    {
        double dx = at.X - Middle.X, dy = at.Y - Middle.Y;
        if (dx * dx + dy * dy < 4) return;
        double degrees = Math.Atan2(dx, -dy) * 180 / Math.PI;
        SetCurrentValue(CenterProperty, Math.Round((degrees + 360) % 360));
    }
}
