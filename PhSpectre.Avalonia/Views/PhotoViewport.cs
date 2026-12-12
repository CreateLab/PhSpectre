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
    private bool _splitDrag;
    private Point? _spotDown;
    private int _spotPointer;

    public PhotoViewport()
    {
        ClipToBounds = true;
        SizeChanged += (_, _) => Report();
        PointerExited += (_, _) => Hover(null);
        DoubleTapped += (_, e) =>
        {
            if (Tool is BrushComponent || _vm?.SpotToolShown == true || _vm?.PickShown == true) return;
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
            or nameof(ProcessViewModel.ShowPhotoView) or nameof(ProcessViewModel.LookIsMasks) or nameof(ProcessViewModel.ShowOriginal)
            or nameof(ProcessViewModel.LookIsPortrait) or nameof(ProcessViewModel.SpotSize) or nameof(ProcessViewModel.PickShown))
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
        if (vm.SplitActive && vm.Original is { } before) RenderSplit(context, vm, before, whole);
        RenderMask(context, vm, whole);
        RenderSpots(context, vm);
        RenderLoupe(context, vm, bitmap, space, shown);
    }

    private double SplitX(ProcessViewModel vm) => Bounds.Width * vm.SplitPos;

    private void RenderSplit(DrawingContext context, ProcessViewModel vm, global::Avalonia.Media.Imaging.Bitmap before, Rect whole)
    {
        double x = SplitX(vm);
        using (context.PushClip(new Rect(0, 0, x, Bounds.Height)))
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = global::Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality }))
            context.DrawImage(before, whole);
        context.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), 4), new Point(x, 0), new Point(x, Bounds.Height));
        context.DrawLine(new Pen(Brushes.White, 2), new Point(x, 0), new Point(x, Bounds.Height));
        var centre = new Point(x, Bounds.Height / 2);
        context.DrawEllipse(new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)), new Pen(Brushes.White, 2), centre, 14, 14);
        context.DrawLine(new Pen(Brushes.White, 2), new Point(x - 6, centre.Y), new Point(x + 6, centre.Y));
    }

    private bool NearSplit(Point p) => _vm is { SplitActive: true } vm && Math.Abs(p.X - SplitX(vm)) <= 18;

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
        if (!_gesture.IsActive && NearSplit(point.Position))
        {
            _splitDrag = true;
            e.Pointer.Capture(this);
            e.PreventGestureRecognition();
            e.Handled = true;
            return;
        }
        if (_vm?.SpotToolShown == true && _spotDown == null) { _spotDown = point.Position; _spotPointer = e.Pointer.Id; }
        // A second finger must not replace the handle the first one is holding.
        bool tool = !_gesture.IsActive && TakesTool(e, point.Position);
        if (!_gesture.IsActive) _hoverMouse = e.Pointer.Type == PointerType.Mouse;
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
        if (_splitDrag && _vm != null && Bounds.Width > 0)
        {
            _vm.SplitPos = p.X / Bounds.Width;
            e.Handled = true;
            return;
        }
        Cursor = NearSplit(p) ? new Cursor(StandardCursorType.SizeWestEast)
            : _vm?.PickShown == true ? new Cursor(StandardCursorType.Cross) : null;
        if (!_gesture.IsActive) _hoverMouse = e.Pointer.Type == PointerType.Mouse;
        Hover(p);
        if (!_gesture.IsActive) return;
        Apply(_gesture.Move(e.Pointer.Id, p.X, p.Y));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_splitDrag) { _splitDrag = false; e.Pointer.Capture(null); return; }
        if (_spotDown is { } down && e.Pointer.Id == _spotPointer)
        {
            _spotDown = null;
            var at = e.GetPosition(this);
            if (Math.Abs(at.X - down.X) < 8 && Math.Abs(at.Y - down.Y) < 8) _vm?.AddSpotAt(at.X, at.Y);
        }
        if (e.Pointer.Type != PointerType.Mouse) Hover(null);
        Apply(_gesture.Up(e.Pointer.Id));
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _splitDrag = false;
        // A touch the system takes away arrives here and must not set a point.
        if (_pickPressed)
        {
            _pickPressed = false;
            Hover(null);
            InvalidateVisual();
        }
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
