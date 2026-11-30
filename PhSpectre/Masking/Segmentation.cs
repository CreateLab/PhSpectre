using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Masking;

public enum PersonClass { Background, Hair, BodySkin, FaceSkin, Clothes, Others }

public sealed record SegmentationResult(IReadOnlyList<float[]> Probabilities, int Width, int Height)
{
    public const int Classes = 6;

    public float[] this[PersonClass c] => Probabilities[(int)c];
}

public sealed record SubjectMap(float[] Values, int Width, int Height);

public interface ISubjectSegmenter
{
    // Null when the model cannot run; a map without any covered pixel means there is no clear subject.
    SubjectMap? Segment(Image<Rgb24> photo);
}

public static class SubjectSegmentation
{
    public static ISubjectSegmenter? Current { get; set; }
}
