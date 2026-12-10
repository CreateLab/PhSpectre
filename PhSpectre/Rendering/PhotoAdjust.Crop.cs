namespace PhSpectre.Rendering;

public sealed partial record PhotoAdjust
{
    public PhotoAdjust Keeping(int photoW, int photoH, double left, double top, double right, double bottom, string? ratio = null)
    {
        var full = this with { Aspect = null, Zoom = 1, PanX = 0, PanY = 0 };
        var (fullW, fullH) = full.OutputSize(photoW, photoH);
        double boxW = (right - left) * fullW, boxH = (bottom - top) * fullH;
        double? aspect;
        if (ratio != null) aspect = CropChoices.First(c => string.Equals(c.Label, ratio, StringComparison.OrdinalIgnoreCase)).Ratio;
        else aspect = CropChoices.MinBy(c => Math.Abs(Math.Log((c.Ratio ?? (double)fullW / fullH) / (boxW / boxH)))).Ratio;

        var framed = full with { Aspect = aspect };
        var (baseW, baseH) = framed.OutputSize(photoW, photoH);
        double zoom = Math.Clamp(Math.Min(baseW / boxW, baseH / boxH), 1, MaxZoom);
        double offsetX = ((left + right) / 2 - 0.5) * fullW, offsetY = ((top + bottom) / 2 - 0.5) * fullH;
        var moved = (framed with { Zoom = (float)zoom, PanX = (float)(offsetX / (baseW / zoom)), PanY = (float)(offsetY / (baseH / zoom)) }).Normalized();
        var (panX, panY) = moved.ClampedPan(photoW, photoH);
        return moved with { PanX = panX, PanY = panY };
    }

    public (double Left, double Top, double Right, double Bottom) KeptArea(int photoW, int photoH)
    {
        var (fullW, fullH) = (this with { Aspect = null, Zoom = 1, PanX = 0, PanY = 0 }).OutputSize(photoW, photoH);
        var (w, h) = OutputSize(photoW, photoH);
        var (panX, panY) = ClampedPan(photoW, photoH);
        double width = (double)w / fullW, height = (double)h / fullH;
        double x = 0.5 + panX * width, y = 0.5 + panY * height;
        return (Math.Max(0, x - width / 2), Math.Max(0, y - height / 2), Math.Min(1, x + width / 2), Math.Min(1, y + height / 2));
    }
}
