using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace PhSpectre.Avalonia.Views;

public class SliderTapToSeek
{
    private const double ThumbWidth = 22;
    private const double TouchSlop = 8;
    private static global::System.WeakReference<Slider>? _lastPressed;
    private static (Slider Slider, IPointer Pointer, Point Start, bool Dragging)? _touch;

    public static readonly AttachedProperty<double> DefaultProperty =
        AvaloniaProperty.RegisterAttached<SliderTapToSeek, Slider, double>("Default");

    public static double GetDefault(Slider slider) => slider.GetValue(DefaultProperty);
    public static void SetDefault(Slider slider, double value) => slider.SetValue(DefaultProperty, value);

    public static void Register()
    {
        InputElement.PointerPressedEvent.AddClassHandler<Slider>(OnPressed, RoutingStrategies.Tunnel);
        InputElement.PointerMovedEvent.AddClassHandler<Slider>(OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<Slider>(OnReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private static void OnPressed(Slider slider, PointerPressedEventArgs e)
    {
        if (!slider.Classes.Contains("v2") || !slider.IsEnabled) return;
        if (!e.GetCurrentPoint(slider).Properties.IsLeftButtonPressed) return;
        bool again = _lastPressed != null && _lastPressed.TryGetTarget(out var last) && last == slider;
        _lastPressed = new(slider);
        if (again && e.ClickCount >= 2)
        {
            slider.Value = GetDefault(slider);
            _touch = null;
            e.Handled = true;
            return;
        }
        if (slider.Orientation != global::Avalonia.Layout.Orientation.Horizontal) return;
        if (e.Pointer.Type != PointerType.Mouse)
        {
            // A finger may be starting a scroll, so nothing moves yet; scroll recognizers still see handled presses.
            _touch = (slider, e.Pointer, e.GetPosition(slider), false);
            e.Handled = true;
            return;
        }
        if (e.Source is Visual v && v.FindAncestorOfType<Thumb>(true) != null) return;
        Seek(slider, e.GetPosition(slider).X);
    }

    private static void OnMoved(Slider slider, PointerEventArgs e)
    {
        if (_touch is not { } touch || touch.Slider != slider || touch.Pointer != e.Pointer) return;
        var at = e.GetPosition(slider);
        if (!touch.Dragging)
        {
            double dx = global::System.Math.Abs(at.X - touch.Start.X), dy = global::System.Math.Abs(at.Y - touch.Start.Y);
            if (global::System.Math.Max(dx, dy) < TouchSlop) return;
            if (dy >= dx) { _touch = null; return; }
            _touch = touch with { Dragging = true };
            e.Pointer.Capture(slider);
            e.PreventGestureRecognition();
        }
        Seek(slider, at.X);
        e.Handled = true;
    }

    private static void OnReleased(Slider slider, PointerReleasedEventArgs e)
    {
        if (_touch is not { } touch || touch.Slider != slider || touch.Pointer != e.Pointer) return;
        _touch = null;
        var at = e.GetPosition(slider);
        if (touch.Dragging || global::System.Math.Abs(at.Y - touch.Start.Y) < TouchSlop) Seek(slider, at.X);
        e.Handled = true;
    }

    private static void Seek(Slider slider, double position)
    {
        double width = slider.Bounds.Width - ThumbWidth - 20;
        if (width <= 0) return;
        double x = position - 10 - ThumbWidth / 2;
        double t = global::System.Math.Clamp(x / width, 0, 1);
        if (slider.IsDirectionReversed) t = 1 - t;
        double value = slider.Minimum + t * (slider.Maximum - slider.Minimum);
        if (slider.IsSnapToTickEnabled && slider.TickFrequency > 0)
            value = slider.Minimum + global::System.Math.Round((value - slider.Minimum) / slider.TickFrequency) * slider.TickFrequency;
        slider.Value = value;
    }
}
