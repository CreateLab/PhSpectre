using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.Metadata.Profiles.Icc;

namespace PhSpectre.Services;

// An exported photo keeps what the source says about itself: date, camera, lens, colour profile. The place it was
// taken is never carried over.
public static class ExportMetadata
{
    // Replaces the metadata of a finished picture with that of the source file. The picture is already upright.
    public static void Carry(string sourcePath, Image target)
    {
        ArgumentNullException.ThrowIfNull(target);
        ExifProfile? exif = null;
        IccProfile? icc = null;
        try
        {
            if (HeifContainerReader.IsHeifFile(sourcePath)) exif = HeifContainerReader.TryReadExifProfile(sourcePath);
            else if (Image.Identify(sourcePath)?.Metadata is { } source)
            {
                exif = source.ExifProfile?.DeepClone();
                icc = source.IccProfile?.DeepClone();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ImageFormatException)
        {
            // The picture is still worth saving without it.
        }

        if (exif != null) Clean(exif, target.Width, target.Height);
        target.Metadata.ExifProfile = exif;
        // The pixels are RGB: a profile for anything else would be wrong for them.
        target.Metadata.IccProfile = icc?.Header.DataColorSpace == IccColorSpaceType.Rgb ? icc : null;
        target.Metadata.XmpProfile = null;
        target.Metadata.IptcProfile = null;
    }

    private static void Clean(ExifProfile exif, int width, int height)
    {
        foreach (var value in exif.Values.ToList())
            if (value.Tag.ToString().StartsWith("GPS", StringComparison.Ordinal)) exif.RemoveValue(value.Tag);
        exif.SetValue(ExifTag.Orientation, (ushort)1);
        exif.SetValue(ExifTag.PixelXDimension, new Number(width));
        exif.SetValue(ExifTag.PixelYDimension, new Number(height));
        // The old thumbnail shows the picture before the edit.
        exif.RemoveValue(ExifTag.JPEGInterchangeFormat);
        exif.RemoveValue(ExifTag.JPEGInterchangeFormatLength);
    }
}
