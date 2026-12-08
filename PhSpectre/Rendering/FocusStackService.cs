using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;

namespace PhSpectre.Rendering;

public static class FocusStackService
{
    public static Task RenderAsync(
        IReadOnlyList<string> sourcePaths,
        string outputPath,
        FocusStackOptions options,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        if (sourcePaths.Count < 2)
            throw new ArgumentException("At least two frames are required.", nameof(sourcePaths));

        return Task.Run(() =>
        {
            using var stacked = FocusStacker.Stack(sourcePaths, options, progress, cancellationToken);
            if (ReadExif(sourcePaths[0]) is { } exif)
            {
                exif.SetValue(ExifTag.Orientation, (ushort)1);
                stacked.Metadata.ExifProfile = exif;
            }
            var temp = outputPath + ".tmp";
            try
            {
                stacked.SaveAsJpeg(temp, new JpegEncoder { Quality = 95 });
                File.Move(temp, outputPath, true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }, cancellationToken);
    }

    private static ExifProfile? ReadExif(string path)
    {
        try
        {
            return Image.Identify(path).Metadata.ExifProfile;
        }
        catch (Exception e) when (e is UnknownImageFormatException or InvalidImageContentException or IOException)
        {
            return null;
        }
    }
}
