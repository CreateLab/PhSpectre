using System;
using System.Globalization;
using global::Avalonia;
using global::Avalonia.Media;
using global::Avalonia.Media.Imaging;
using PhSpectre.Avalonia.ViewModels;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.Views;

public sealed partial class PhotoViewport
{
    private const double LoupeRadius = 56, LoupeMagnify = 5, MouseLift = 84, TouchLift = 112, SwatchRadius = 12;

    private bool _pickPressed;
    private bool _hoverMouse;

    private void ApplyPick(Gesture gesture)
    {
        if (gesture.Step is GestureStep.ToolEnd) _vm?.PickAt(gesture.X, gesture.Y);
        if (gesture.Step is GestureStep.ToolEnd or GestureStep.ToolCancel) _pickPressed = false;
        InvalidateVisual();
    }

    private void RenderLoupe(DrawingContext context, ProcessViewModel vm, Bitmap bitmap, ViewSpace space, SixLabors.ImageSharp.RectangleF shown)
    {
        if (_hover is not { } at || !(_hoverMouse || _pickPressed)) return;
        if (vm.PickSampleAt(at.X, at.Y) is not { } sample) return;

        double lift = _hoverMouse ? MouseLift : TouchLift;
        double cy = at.Y - lift - LoupeRadius < 0 ? at.Y + lift : at.Y - lift;
        double cx = Math.Clamp(at.X, LoupeRadius + 4, Math.Max(LoupeRadius + 4, Bounds.Width - LoupeRadius - 4));
        var centre = new Point(cx, cy);
        var lens = new Rect(cx - LoupeRadius, cy - LoupeRadius, LoupeRadius * 2, LoupeRadius * 2);

        var magnify = Matrix.CreateTranslation(-at.X, -at.Y) * Matrix.CreateScale(LoupeMagnify, LoupeMagnify)
            * Matrix.CreateTranslation(cx, cy);
        using (context.PushGeometryClip(new EllipseGeometry(lens)))
        {
            context.FillRectangle(Brushes.Black, lens);
            using (context.PushTransform(magnify))
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            {
                context.DrawImage(bitmap, new Rect(shown.X, shown.Y, shown.Width, shown.Height));
                if (vm.NeedsTiles) RenderTiles(context, vm, space, shown);
            }
        }
        context.DrawEllipse(null, Shadow, centre, LoupeRadius, LoupeRadius);
        context.DrawEllipse(null, new Pen(Brushes.White, 2), centre, LoupeRadius, LoupeRadius);
        context.DrawEllipse(null, Shadow, centre, 4, 4);
        context.DrawEllipse(null, Line, centre, 4, 4);

        var colour = Color.FromRgb(Byte(sample.X), Byte(sample.Y), Byte(sample.Z));
        var text = new FormattedText(string.Create(CultureInfo.InvariantCulture, $"R {colour.R}  G {colour.G}  B {colour.B}"),
            CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);
        double width = text.Width + SwatchRadius * 2 + 20, top = cy + LoupeRadius + 6;
        double left = Math.Clamp(cx - width / 2, 4, Math.Max(4, Bounds.Width - width - 4));
        var pill = new Rect(left, top, width, SwatchRadius * 2 + 6);
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(215, 0, 0, 0)), null, pill, pill.Height / 2, pill.Height / 2);
        context.DrawEllipse(new SolidColorBrush(colour), Line, new Point(pill.X + 3 + SwatchRadius, pill.Center.Y), SwatchRadius, SwatchRadius);
        context.DrawText(text, new Point(pill.X + SwatchRadius * 2 + 11, pill.Center.Y - text.Height / 2));

        static byte Byte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
    }
}
