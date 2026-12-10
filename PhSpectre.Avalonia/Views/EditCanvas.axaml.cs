using System;
using System.ComponentModel;
using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Input;
using global::Avalonia.Media;
using PhSpectre.Avalonia.ViewModels;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.Views;

public partial class EditCanvas : UserControl
{
    private readonly Grid? _host;
    private readonly Border? _window;
    private readonly Canvas? _canvas;
    private readonly Image? _image;
    private readonly ViewGesture _gesture = new();
    private ProcessViewModel? _vm;
    private double _dispW, _dispH;

    public EditCanvas()
    {
        InitializeComponent();
        _host = this.FindControl<Grid>("CropHost");
        _window = this.FindControl<Border>("CropWindow");
        _canvas = this.FindControl<Canvas>("CropCanvas");
        _image = this.FindControl<Image>("CropImage");
        if (_host == null) return;
        _host.SizeChanged += (_, _) => Relayout();
        _host.PointerPressed += OnPressed;
        _host.PointerMoved += OnMoved;
        _host.PointerReleased += OnReleased;
        _host.PointerCaptureLost += (_, e) => _gesture.Up(e.Pointer.Id);
        _host.PointerWheelChanged += (_, e) =>
        {
            ZoomCrop(Math.Pow(1.1, e.Delta.Y));
            e.Handled = true;
        };
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) { _vm.PropertyChanged -= OnVmChanged; _vm.Adjust.PropertyChanged -= OnAdjustChanged; }
            _vm = DataContext as ProcessViewModel;
            if (_vm != null) { _vm.PropertyChanged += OnVmChanged; _vm.Adjust.PropertyChanged += OnAdjustChanged; }
            Relayout();
        };
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProcessViewModel.CropBase) or nameof(ProcessViewModel.ShowCropView))
            Relayout();
    }

    private void OnAdjustChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is nameof(AdjustViewModel.Straighten) or nameof(AdjustViewModel.Zoom)
            or nameof(AdjustViewModel.CropIndex) or nameof(AdjustViewModel.PanX) or nameof(AdjustViewModel.PanY))
            Relayout();
    }

    private void Relayout()
    {
        if (_vm is not { ShowCropView: true, CropBase: { } bmp } || _host == null || _window == null || _canvas == null || _image == null) return;
        var (cw, ch) = _vm.CropOutputSize();
        double aw = _host.Bounds.Width, ah = _host.Bounds.Height;
        if (cw <= 0 || ch <= 0 || aw <= 0 || ah <= 0) return;
        double k = Math.Min(aw / cw, ah / ch);
        _dispW = cw * k; _dispH = ch * k;
        _window.Width = _canvas.Width = _dispW;
        _window.Height = _canvas.Height = _dispH;
        double iw = bmp.PixelSize.Width * k, ih = bmp.PixelSize.Height * k;
        _image.Width = iw; _image.Height = ih;
        Canvas.SetLeft(_image, (_dispW - iw) / 2);
        Canvas.SetTop(_image, (_dispH - ih) / 2);
        _image.RenderTransform = new TransformGroup
        {
            Children =
            {
                new RotateTransform(_vm.Adjust.Quarter * 90 + _vm.Adjust.Straighten),
                new TranslateTransform(-_vm.Adjust.PanX * _dispW, -_vm.Adjust.PanY * _dispH),
                new ScaleTransform(_vm.Adjust.Value.FlipHorizontal ? -1 : 1, _vm.Adjust.Value.FlipVertical ? -1 : 1),
            }
        };
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_host == null) return;
        var point = e.GetCurrentPoint(_host);
        if (e.Pointer.Type == PointerType.Mouse && !point.Properties.IsLeftButtonPressed) return;
        _gesture.Down(e.Pointer.Id, point.Position.X, point.Position.Y, tool: false);
        e.Pointer.Capture(_host);
        e.PreventGestureRecognition();
        _host.Cursor = new Cursor(StandardCursorType.SizeAll);
        e.Handled = true;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_host == null || !_gesture.IsActive) return;
        var p = e.GetPosition(_host);
        var gesture = _gesture.Move(e.Pointer.Id, p.X, p.Y);
        if (gesture.Step == GestureStep.Pinch) ZoomCrop(gesture.Scale);
        if (gesture.Step is GestureStep.Pan or GestureStep.Pinch && _dispW > 0 && _dispH > 0)
            _vm?.PanBy(gesture.Dx / _dispW, gesture.Dy / _dispH);
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_host == null) return;
        _gesture.Up(e.Pointer.Id);
        e.Pointer.Capture(null);
        if (!_gesture.IsActive) _host.Cursor = Cursor.Default;
    }

    private void ZoomCrop(double factor)
    {
        if (_vm != null) _vm.Adjust.Zoom = Math.Clamp(_vm.Adjust.Zoom * factor, 1, _vm.MaxZoom);
    }
}
