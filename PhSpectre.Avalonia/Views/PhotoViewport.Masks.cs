using System;
using global::Avalonia;
using global::Avalonia.Input;
using global::Avalonia.Media;
using PhSpectre.Avalonia.ViewModels;
using PhSpectre.Masking;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.Views;

public sealed partial class PhotoViewport
{
    private const double TouchReach = 22, MouseReach = 12, HandleRadius = 7;

    private static readonly Pen Shadow = new(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 3);
    private static readonly Pen Line = new(Brushes.White, 1);

    private MaskHandle _handle;
    private bool _erase;
    private Point? _hover;

    private MaskComponent? Tool =>
        _vm is { MaskToolsShown: true, ShowOriginal: false, PanHeld: false } vm ? vm.Masks.SelectedComponent : null;

    // Whether a press here works on the mask rather than moving the picture.
    private bool TakesTool(PointerPressedEventArgs e, Point at)
    {
        _handle = MaskHandle.None;
        _pickPressed = false;
        if (_vm?.PickShown == true)
            return _pickPressed = e.Pointer.Type != PointerType.Mouse || e.GetCurrentPoint(this).Properties.IsLeftButtonPressed;
        if (_vm == null || Tool is not { } component) return false;
        if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return false;
        if (component is BrushComponent)
        {
            _erase = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            return true;
        }
        if (_vm.ScreenMapping() is not { } map) return false;
        var (w, h) = _vm.SourceSize;
        _handle = MaskHandles.Hit(component, w, h, map.ToScreen, map.ToSource, at.X, at.Y,
            e.Pointer.Type == PointerType.Mouse ? MouseReach : TouchReach);
        return _handle != MaskHandle.None;
    }

    private void ApplyTool(Gesture gesture)
    {
        if (_vm == null) return;
        if (_pickPressed)
        {
            ApplyPick(gesture);
            return;
        }
        if (gesture.Step == GestureStep.ToolCancel)
        {
            _vm.Masks.CancelTool();
            return;
        }
        if (gesture.Step == GestureStep.ToolEnd)
        {
            _vm.Masks.EndStroke();
            _vm.Masks.EndDrag();
            return;
        }
        if (_vm.ScreenMapping() is not { } map) return;
        var (u, v) = map.ToSource(gesture.X, gesture.Y);
        bool brush = _handle == MaskHandle.None;
        if (gesture.Step == GestureStep.ToolBegin)
        {
            if (brush) _vm.Masks.BeginStroke(u, v, _erase);
            else _vm.Masks.BeginDrag(_handle, u, v);
        }
        else if (brush) _vm.Masks.ContinueStroke(u, v);
        else _vm.Masks.DragTo(u, v);
    }

    private void RenderMask(DrawingContext context, ProcessViewModel vm, Rect picture)
    {
        if (!vm.MaskToolsShown || vm.ShowOriginal) return;
        var shown = vm.Picture;
        double scale = picture.Width / shown.Size.Width;
        if (vm.MaskTint is { } tint && vm.Masks.ShowTint)
            context.DrawImage(tint, new Rect(picture.X + shown.Photo.X * scale, picture.Y + shown.Photo.Y * scale,
                shown.Photo.Width * scale, shown.Photo.Height * scale));
        if (vm.Masks.SelectedComponent is not { } component || vm.ScreenMapping() is not { } map) return;

        var (w, h) = vm.SourceSize;
        foreach (var outline in MaskHandles.Outlines(component, w, h))
        {
            var path = Path(outline.Count, i => map.ToScreen(outline[i].U, outline[i].V));
            context.DrawGeometry(null, Shadow, path);
            context.DrawGeometry(null, Line, path);
        }
        foreach (var (_, u, v) in MaskHandles.Points(component, w, h))
        {
            var (x, y) = map.ToScreen(u, v);
            context.DrawEllipse(Brushes.White, Shadow, new Point(x, y), HandleRadius, HandleRadius);
        }
        if (component is BrushComponent) RenderBrush(context, vm, map.ToScreen, map.PixelSize * Math.Max(w, h));
    }

    private void RenderBrush(DrawingContext context, ProcessViewModel vm, Func<double, double, (double X, double Y)> toScreen,
        double longSide)
    {
        if (vm.Masks.Draft is { } draft)
        {
            // One path, so a stroke drawn over itself does not get darker, as in the mask.
            var colour = draft.Erase ? Color.FromRgb(255, 255, 255) : Color.FromRgb(255, 40, 40);
            var pen = new Pen(new SolidColorBrush(colour, 0.15 + 0.35 * draft.Flow / 100), Math.Max(1, draft.Size * longSide),
                lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            var points = draft.Points;
            context.DrawGeometry(null, pen, Path(Math.Max(2, points.Count), i =>
            {
                var p = points[Math.Min(i, points.Count - 1)];
                var (x, y) = toScreen(p.X, p.Y);
                return (i >= points.Count ? x + 0.01 : x, y);
            }));
        }
        if (_hover is not { } at) return;
        double radius = Math.Max(2, vm.Masks.BrushShare * longSide / 2), inner = radius * (1 - vm.Masks.BrushFeather / 100);
        context.DrawEllipse(null, Shadow, at, radius, radius);
        context.DrawEllipse(null, Line, at, radius, radius);
        if (inner > 1) context.DrawEllipse(null, Line, at, inner, inner);
    }

    private static StreamGeometry Path(int count, Func<int, (double X, double Y)> at)
    {
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        for (int i = 0; i < count; i++)
        {
            var (x, y) = at(i);
            if (i == 0) path.BeginFigure(new Point(x, y), false);
            else path.LineTo(new Point(x, y));
        }
        path.EndFigure(false);
        return geometry;
    }

    private void Hover(Point? at)
    {
        _hover = at;
        if (Tool is BrushComponent || _vm?.SpotToolShown == true || _vm?.PickShown == true) InvalidateVisual();
    }

    private void RenderSpots(DrawingContext context, ProcessViewModel vm)
    {
        if (!vm.SpotToolShown || vm.ScreenMapping() is not { } map) return;
        var (w, h) = vm.SourceSize;
        double longSide = map.PixelSize * Math.Max(w, h);
        var lens = LensWarp.For(vm.Adjust.Value, w, h);
        foreach (var spot in vm.Adjust.Value.Spots?.Items ?? [])
        {
            var (cx, cy) = lens.ToCorrected(spot.X, spot.Y);
            var (cdx, cdy) = lens.ToCorrected(spot.X + spot.Dx, spot.Y + spot.Dy);
            var (x, y) = map.ToScreen(cx, cy);
            var (sx, sy) = map.ToScreen(cdx, cdy);
            double radius = Math.Max(3, spot.Radius * longSide);
            context.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 1, DashStyle.Dash), new Point(x, y), new Point(sx, sy));
            context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 1, DashStyle.Dash), new Point(sx, sy), radius, radius);
            context.DrawEllipse(null, Shadow, new Point(x, y), radius, radius);
            context.DrawEllipse(null, Line, new Point(x, y), radius, radius);
        }
        if (_hover is not { } at) return;
        double cursor = Math.Max(3, vm.SpotSize / 100.0 * longSide);
        context.DrawEllipse(null, Shadow, at, cursor, cursor);
        context.DrawEllipse(null, Line, at, cursor, cursor);
    }
}
