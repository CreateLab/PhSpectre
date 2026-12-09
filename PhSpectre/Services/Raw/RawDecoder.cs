using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Tiff;
using SixLabors.ImageSharp.Metadata;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Services.Raw;

public sealed class RawDecoder : ImageDecoder
{
    public static readonly RawDecoder Instance = new();

    private const int ExifPrefixLength = 4 << 20;

    private static readonly ExifTag[] StructuralTags =
    [
        ExifTag.ImageWidth, ExifTag.ImageLength, ExifTag.BitsPerSample, ExifTag.Compression,
        ExifTag.PhotometricInterpretation, ExifTag.StripOffsets, ExifTag.StripByteCounts,
        ExifTag.SamplesPerPixel, ExifTag.RowsPerStrip, ExifTag.PlanarConfiguration,
        ExifTag.SubIFDs, ExifTag.JPEGInterchangeFormat, ExifTag.JPEGInterchangeFormatLength,
        ExifTag.SubfileType, ExifTag.TileOffsets, ExifTag.TileByteCounts, ExifTag.TileWidth, ExifTag.TileLength
    ];

    protected override ImageInfo Identify(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
    {
        stream = Seekable(stream);
        if (RawDevelopment.TryIdentify(stream) is { } size)
            return new ImageInfo(new PixelTypeInfo(24), size, new ImageMetadata { ExifProfile = ReadExif(stream) });

        var (jpeg, exif) = ReadPreview(stream);
        var info = JpegDecoder.Instance.Identify(options, new MemoryStream(jpeg));
        if (exif != null) info.Metadata.ExifProfile = exif;
        return new ImageInfo(new PixelTypeInfo(24), info.Size, info.Metadata);
    }

    protected override Image<TPixel> Decode<TPixel>(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
    {
        stream = Seekable(stream);
        if (RawDevelopment.TryDevelop(stream, options.TargetSize) is { } developed)
        {
            if (ReadExif(stream) is { } developedExif) developed.Metadata.ExifProfile = developedExif;
            if ((object)developed is Image<TPixel> same) return same;
            using (developed) return developed.CloneAs<TPixel>();
        }

        var (jpeg, exif) = ReadPreview(stream);
        var image = JpegDecoder.Instance.Decode<TPixel>(options, new MemoryStream(jpeg));
        if (exif != null) image.Metadata.ExifProfile = exif;
        return image;
    }

    protected override Image Decode(DecoderOptions options, Stream stream, CancellationToken cancellationToken) =>
        Decode<Rgb24>(options, stream, cancellationToken);

    private static Stream Seekable(Stream stream)
    {
        if (stream.CanSeek) return stream;
        var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy;
    }

    private static ExifProfile? ReadExif(Stream stream)
    {
        byte[]? jpeg = null;
        if (RawPreviewExtractor.Find(stream) is { } preview)
        {
            jpeg = new byte[preview.Length];
            stream.Position = preview.Offset;
            stream.ReadExactly(jpeg);
        }

        return ReadContainerExif(stream, jpeg);
    }

    private static (byte[] Jpeg, ExifProfile? Exif) ReadPreview(Stream stream)
    {
        var preview = RawPreviewExtractor.Find(stream)
            ?? throw new InvalidImageContentException("This RAW file has no embedded JPEG preview.");

        var jpeg = new byte[preview.Length];
        stream.Position = preview.Offset;
        stream.ReadExactly(jpeg);

        return (jpeg, ReadContainerExif(stream, jpeg));
    }

    private static ExifProfile? ReadContainerExif(Stream stream, byte[]? jpeg)
    {
        Span<byte> head = stackalloc byte[12];
        stream.Position = 0;
        if (stream.Read(head) != 12) return null;
        if (head.Slice(4, 8).SequenceEqual("ftypcrx "u8)) return WithJpegOrientation(Cr3Exif.Read(stream), jpeg);
        if (!RawSignature.HasTiffContainer(head)) return jpeg == null ? null : JpegExif(jpeg);

        ExifProfile? container;
        try
        {
            var prefix = new byte[(int)Math.Min(stream.Length, ExifPrefixLength)];
            stream.Position = 0;
            stream.ReadExactly(prefix);
            if (prefix[0] == 'I') { prefix[2] = 0x2A; prefix[3] = 0; }
            else { prefix[2] = 0; prefix[3] = 0x2A; }
            container = new ExifProfile(prefix);
            _ = container.Values.Count;
        }
        catch (Exception)
        {
            return null;
        }

        foreach (var tag in StructuralTags) container.RemoveValue(tag);
        return WithJpegOrientation(container, jpeg);
    }

    private static ExifProfile? JpegExif(byte[] jpeg) =>
        JpegDecoder.Instance.Identify(new DecoderOptions(), new MemoryStream(jpeg)).Metadata.ExifProfile;

    private static ExifProfile? WithJpegOrientation(ExifProfile? profile, byte[]? jpeg)
    {
        if (profile == null || jpeg == null || profile.TryGetValue(ExifTag.Orientation, out _)) return profile;
        var fromJpeg = JpegDecoder.Instance.Identify(new DecoderOptions(), new MemoryStream(jpeg)).Metadata.ExifProfile;
        if (fromJpeg != null && fromJpeg.TryGetValue(ExifTag.Orientation, out var orientation))
            profile.SetValue(ExifTag.Orientation, orientation.Value);
        return profile;
    }
}
