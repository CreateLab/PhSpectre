using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.Metadata.Profiles.Icc;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Services;

public static class ExportMetadata
{
    public static void Carry(string sourcePath, Image target, bool toSrgb = false, ExportSettingsNote? note = null)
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
        }

        if (exif != null) Clean(exif, target.Width, target.Height);
        target.Metadata.ExifProfile = exif;
        if (toSrgb && icc != null && target is Image<Rgb24> rgb && IccToSrgb.TryConvert(rgb, icc)) icc = null;
        target.Metadata.IccProfile = icc?.Header.DataColorSpace == IccColorSpaceType.Rgb ? icc : null;
        target.Metadata.XmpProfile = note?.ToXmp();
        target.Metadata.IptcProfile = null;
    }

    private static void Clean(ExifProfile exif, int width, int height)
    {
        foreach (var value in exif.Values.ToList())
            if (value.Tag.ToString().StartsWith("GPS", StringComparison.Ordinal)) exif.RemoveValue(value.Tag);
        exif.SetValue(ExifTag.Orientation, (ushort)1);
        exif.SetValue(ExifTag.PixelXDimension, new Number(width));
        exif.SetValue(ExifTag.PixelYDimension, new Number(height));
        exif.RemoveValue(ExifTag.JPEGInterchangeFormat);
        exif.RemoveValue(ExifTag.JPEGInterchangeFormatLength);
    }
}
