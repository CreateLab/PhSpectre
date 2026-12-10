using System;
using System.IO;
using System.Threading;
using Android.Graphics;
using PhSpectre.Avalonia.Services;
using PhSpectre.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Metadata;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using ImageDecoder = SixLabors.ImageSharp.Formats.ImageDecoder;

namespace PhSpectre.Android;

internal sealed class HeifBitmapDecoder : ImageDecoder
{
    public static readonly HeifBitmapDecoder Instance = new();

    protected override ImageInfo Identify(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
    {
        var data = ReadAll(stream);
        var bounds = Bounds(data);
        var exif = ReadExif(data);
        bool sideways = exif != null && exif.TryGetValue(ExifTag.Orientation, out var o) && o.Value is >= 5 and <= 8;
        var size = sideways ? new Size(bounds.OutHeight, bounds.OutWidth) : new Size(bounds.OutWidth, bounds.OutHeight);
        return new ImageInfo(new PixelTypeInfo(24), size, new ImageMetadata { ExifProfile = Upright(exif) });
    }

    protected override Image<TPixel> Decode<TPixel>(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
    {
        var data = ReadAll(stream);
        var bounds = Bounds(data);
        int sampleSize = options.TargetSize is { } target
            ? NativeImageDecoder.SampleSize(bounds.OutWidth, bounds.OutHeight, Math.Max(target.Width, target.Height))
            : 1;
        using var bitmap = DecodeUpright(data, sampleSize);
        using var pixels = NativeImageDecoder.ToImage(bitmap);
        var image = pixels.CloneAs<TPixel>();
        image.Metadata.ExifProfile = Upright(ReadExif(data));
        if (options.TargetSize != null) ScaleToTargetSize(options, image);
        return image;
    }

    protected override Image Decode(DecoderOptions options, Stream stream, CancellationToken cancellationToken) =>
        Decode<Rgb24>(options, stream, cancellationToken);

    private static byte[] ReadAll(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static BitmapFactory.Options Bounds(byte[] data)
    {
        var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeByteArray(data, 0, data.Length, bounds);
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0) throw Failed("BitmapFactory could not read the HEIF header");
        return bounds;
    }

    // Not BitmapFactory: it returns HEIF unrotated, ImageDecoder applies the rotation.
    private static Bitmap DecodeUpright(byte[] data, int sampleSize)
    {
        try
        {
            using var buffer = Java.Nio.ByteBuffer.Wrap(data)!;
            using var source = global::Android.Graphics.ImageDecoder.CreateSource(buffer);
            using var setup = new SoftwareBitmap(sampleSize);
            return global::Android.Graphics.ImageDecoder.DecodeBitmap(source, setup);
        }
        catch (Java.IO.IOException ex)
        {
            throw Failed($"ImageDecoder could not decode the HEIF: {ex.Message}");
        }
    }

    private sealed class SoftwareBitmap(int sampleSize) : Java.Lang.Object, global::Android.Graphics.ImageDecoder.IOnHeaderDecodedListener
    {
        public void OnHeaderDecoded(global::Android.Graphics.ImageDecoder decoder,
            global::Android.Graphics.ImageDecoder.ImageInfo info, global::Android.Graphics.ImageDecoder.Source source)
        {
            decoder.Allocator = ImageDecoderAllocator.Software;
            decoder.SetTargetSampleSize(sampleSize);
        }
    }

    private static ExifProfile? ReadExif(byte[] data)
    {
        using var stream = new MemoryStream(data, writable: false);
        return HeifContainerReader.TryReadExifProfile(stream);
    }

    private static ExifProfile? Upright(ExifProfile? exif)
    {
        exif?.SetValue(ExifTag.Orientation, (ushort)1);
        return exif;
    }

    private static InvalidImageContentException Failed(string reason)
    {
        var error = new InvalidImageContentException(reason);
        AppLogger.LogError("HEIF decode failed", error);
        return error;
    }
}
