using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.ColorGrading;

public static class ThumbnailRenderer
{
    public static byte[] Render(Image<Rgb24> smallSource, object grade)
    {
        ArgumentNullException.ThrowIfNull(smallSource);
        var stack = new GradeStack();
        switch (grade)
        {
            case LrPreset p: stack.Preset = p; break;
            case CubeLut l: stack.Lut = l; break;
            case SavedLook s: stack.Saved = s; break;
            default: throw new ArgumentException("Expected a preset, a LUT or a saved look.", nameof(grade));
        }
        using var img = smallSource.Clone();
        stack.Apply(img, detail: false);
        using var ms = new MemoryStream();
        img.SaveAsBmp(ms);
        return ms.ToArray();
    }
}
