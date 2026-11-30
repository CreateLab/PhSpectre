using SixLabors.ImageSharp;

namespace PhSpectre.Rendering;

// Screen sizes are in device-independent units, image sizes in pixels of the full-resolution picture.
public readonly record struct ViewSpace(double ViewWidth, double ViewHeight, double ImageWidth, double ImageHeight,
    double MarginLeft = 0, double MarginTop = 0, double MarginRight = 0, double MarginBottom = 0, double Scaling = 1)
{
    public bool IsEmpty => ImageWidth <= 0 || ImageHeight <= 0
        || ViewWidth <= MarginLeft + MarginRight || ViewHeight <= MarginTop + MarginBottom;

    public double Fit => Math.Min((ViewWidth - MarginLeft - MarginRight) / ImageWidth, (ViewHeight - MarginTop - MarginBottom) / ImageHeight);

    public double MaxZoom => Math.Max(2, 2 / (Fit * Scaling));

    // One image pixel on one screen pixel, or on two where screen pixels are very small.
    public double ActualZoom => Math.Clamp((Scaling >= 2 ? 2 : 1) / (Fit * Scaling), 1, MaxZoom);

    internal double CentreX => (MarginLeft + ViewWidth - MarginRight) / 2;
    internal double CentreY => (MarginTop + ViewHeight - MarginBottom) / 2;
}

// Zoom is relative to the fitted size; the centre is the point of the picture shown in the middle, 0..1.
public readonly record struct ViewState(double Zoom, double X, double Y)
{
    public static ViewState Fitted { get; } = new(1, 0.5, 0.5);

    public bool IsFitted => Zoom <= 1.0001;

    public RectangleF Picture(in ViewSpace space)
    {
        double scale = space.Fit * Zoom, w = space.ImageWidth * scale, h = space.ImageHeight * scale;
        return new RectangleF((float)(space.CentreX - X * w), (float)(space.CentreY - Y * h), (float)w, (float)h);
    }

    public (double X, double Y) ToImage(in ViewSpace space, double screenX, double screenY)
    {
        double scale = space.Fit * Zoom;
        return (X + (screenX - space.CentreX) / (space.ImageWidth * scale), Y + (screenY - space.CentreY) / (space.ImageHeight * scale));
    }

    public (double X, double Y) ToScreen(in ViewSpace space, double imageX, double imageY)
    {
        double scale = space.Fit * Zoom;
        return (space.CentreX + (imageX - X) * space.ImageWidth * scale, space.CentreY + (imageY - Y) * space.ImageHeight * scale);
    }

    public ViewState ZoomAt(in ViewSpace space, double zoom, double screenX, double screenY)
    {
        if (space.IsEmpty) return this;
        var (ix, iy) = ToImage(space, screenX, screenY);
        double next = Math.Clamp(zoom, 1, space.MaxZoom), scale = space.Fit * next;
        return new ViewState(next, ix - (screenX - space.CentreX) / (space.ImageWidth * scale),
            iy - (screenY - space.CentreY) / (space.ImageHeight * scale)).Clamped(space);
    }

    public ViewState Pan(in ViewSpace space, double dx, double dy)
    {
        if (space.IsEmpty) return this;
        double scale = space.Fit * Zoom;
        return new ViewState(Zoom, X - dx / (space.ImageWidth * scale), Y - dy / (space.ImageHeight * scale)).Clamped(space);
    }

    public ViewState Clamped(in ViewSpace space)
    {
        if (space.IsEmpty) return Fitted;
        double zoom = Math.Clamp(Zoom, 1, space.MaxZoom), scale = space.Fit * zoom;
        return new ViewState(zoom, Axis(X, space.ImageWidth * scale, space.ViewWidth, space.CentreX),
            Axis(Y, space.ImageHeight * scale, space.ViewHeight, space.CentreY));

        // A picture smaller than the view stays centred; a larger one leaves no gap at either edge.
        static double Axis(double at, double size, double view, double centre)
        {
            double low = centre / size, high = 1 - (view - centre) / size;
            return size <= view || low > high ? 0.5 : Math.Clamp(at, low, high);
        }
    }

    public RectangleF Visible(in ViewSpace space)
    {
        var (left, top) = ToImage(space, 0, 0);
        var (right, bottom) = ToImage(space, space.ViewWidth, space.ViewHeight);
        return RectangleF.FromLTRB((float)Math.Clamp(left, 0, 1), (float)Math.Clamp(top, 0, 1),
            (float)Math.Clamp(right, 0, 1), (float)Math.Clamp(bottom, 0, 1));
    }
}
