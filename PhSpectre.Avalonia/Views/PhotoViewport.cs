using System;
using System.ComponentModel;
using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Input;
using global::Avalonia.Media;
using PhSpectre.Avalonia.ViewModels;
using PhSpectre.Masking;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.Views;

public sealed partial class PhotoViewport : Control
{
    private const double WheelStep = 1.2;

    private readonly ViewGesture _gesture = new();
    private ProcessViewModel? _vm;

    public PhotoViewport()
    {
        ClipToBounds = true;
        SizeChanged += (_, _) => Report();
        PointerExited += (_, _) => Hover(null);
        DoubleTapped += (_, e) =>
        {
            if (Tool is BrushComponent) return;
            var p = e.GetPosition(this);
            _vm?.ToggleZoom(p.X, p.Y);
            e.Handled = true;
        };
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) { _vm.PropertyChanged -= OnVmChanged; _vm.ViewChanged -= InvalidateVisual; }
            _vm = DataContext as ProcessViewModel;
            if (_vm != null) { _vm.PropertyChanged += OnVmChanged; _vm.ViewChanged += InvalidateVisual; }
            Report();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Report();
    }

    private void Report()
    {
        if (_vm == null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        _vm.SetViewport(Bounds.Width, Bounds.Height, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        InvalidateVisual();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProcessViewModel.Shown) or nameof(ProcessViewModel.StageMargin)
            or nameof(ProcessViewModel.ShowPhotoView) or nameof(ProcessViewModel.LookIsMasks) or nameof(ProcessViewModel.ShowOriginal))
            InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_vm is not { Shown: { } bitmap } vm) return;
        var space = vm.Space;
        if (space.IsEmpty) return;
        var shown = vm.View.Picture(space);
        var whole = new Rect(shown.X, shown.Y, shown.Width, shown.Height);
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = global::Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality }))
            context.DrawImage(bitmap, whole);
        if (vm.NeedsTiles) RenderTiles(context, vm, space, shown);
        RenderMask(context, vm, whole);
    }

    private void RenderTiles(DrawingContext context, ProcessViewModel vm, ViewSpace space, SixLabors.ImageSharp.RectangleF shown)
    {
        var picture = vm.Picture;
        double scale = (double)shown.Width / picture.Size.Width, device = space.Scaling;
        var mode = scale * device >= 0.999
            ? global::Avalonia.Media.Imaging.BitmapInterpolationMode.None
            : global::Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality;
        using var options = context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = mode });
        foreach (var (at, tile) in vm.Tiles)
        {
            double left = Snap(shown.X + (picture.Photo.X + at.Left) * scale), top = Snap(shown.Y + (picture.Photo.Y + at.Top) * scale);
            double right = Snap(shown.X + (picture.Photo.X + at.Right) * scale), bottom = Snap(shown.Y + (picture.Photo.Y + at.Bottom) * scale);
            var area = new Rect(left, top, right - left, bottom - top);
            if (area.Intersects(new Rect(Bounds.Size))) context.DrawImage(tile, area);
        }

        // Shared edges must land on the same screen pixel, or seams show between tiles.
        double Snap(double v) => Math.Round(v * device) / device;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_vm == null) return;
        var p = e.GetPosition(this);
        _vm.ZoomAt(_vm.View.Zoom * Math.Pow(WheelStep, e.Delta.Y), p.X, p.Y);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (e.Pointer.Type == PointerType.Mouse && !point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed) return;
        // A second finger must not replace the handle the first one is holding.
        bool tool = !_gesture.IsActive && TakesTool(e, point.Position);
        Hover(point.Position);
        Apply(_gesture.Down(e.Pointer.Id, point.Position.X, point.Position.Y, tool));
        e.Pointer.Capture(this);
        e.PreventGestureRecognition();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        Hover(p);
        if (!_gesture.IsActive) return;
        Apply(_gesture.Move(e.Pointer.Id, p.X, p.Y));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Type != PointerType.Mouse) Hover(null);
        Apply(_gesture.Up(e.Pointer.Id));
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        Apply(_gesture.Up(e.Pointer.Id));
    }

    private void Apply(Gesture gesture)
    {
        if (_vm == null) return;
        switch (gesture.Step)
        {
            case GestureStep.Pan:
                _vm.PanView(gesture.Dx, gesture.Dy);
                break;
            case GestureStep.Pinch:
                _vm.ZoomAt(_vm.View.Zoom * gesture.Scale, gesture.X - gesture.Dx, gesture.Y - gesture.Dy);
                _vm.PanView(gesture.Dx, gesture.Dy);
                break;
            case GestureStep.ToolBegin or GestureStep.ToolMove or GestureStep.ToolEnd or GestureStep.ToolCancel:
                ApplyTool(gesture);
                break;
        }
    }
}
