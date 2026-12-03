using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Tiff;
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
        var (jpeg, exif) = ReadPreview(stream);
        var info = JpegDecoder.Instance.Identify(options, new MemoryStream(jpeg));
        if (exif != null) info.Metadata.ExifProfile = exif;
        return new ImageInfo(new PixelTypeInfo(24), info.Size, info.Metadata);
    }

    protected override Image<TPixel> Decode<TPixel>(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
    {
        var (jpeg, exif) = ReadPreview(stream);
        var image = JpegDecoder.Instance.Decode<TPixel>(options, new MemoryStream(jpeg));
        if (exif != null) image.Metadata.ExifProfile = exif;
        return image;
    }

    protected override Image Decode(DecoderOptions options, Stream stream, CancellationToken cancellationToken) =>
        Decode<Rgb24>(options, stream, cancellationToken);

    private static (byte[] Jpeg, ExifProfile? Exif) ReadPreview(Stream stream)
    {
        if (!stream.CanSeek)
        {
            var copy = new MemoryStream();
            stream.CopyTo(copy);
            stream = copy;
        }

        var preview = RawPreviewExtractor.Find(stream)
            ?? throw new InvalidImageContentException("This RAW file has no embedded JPEG preview.");

        var jpeg = new byte[preview.Length];
        stream.Position = preview.Offset;
        stream.ReadExactly(jpeg);

        return (jpeg, ReadContainerExif(stream, jpeg));
    }

    private static ExifProfile? ReadContainerExif(Stream stream, byte[] jpeg)
    {
        Span<byte> head = stackalloc byte[12];
        stream.Position = 0;
        if (stream.Read(head) != 12) return null;
        if (head.Slice(4, 8).SequenceEqual("ftypcrx "u8)) return WithJpegOrientation(Cr3Exif.Read(stream), jpeg);
        if (!RawSignature.HasTiffContainer(head)) return null;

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

    private static ExifProfile? WithJpegOrientation(ExifProfile? profile, byte[] jpeg)
    {
        if (profile == null || profile.TryGetValue(ExifTag.Orientation, out _)) return profile;
        var fromJpeg = JpegDecoder.Instance.Identify(new DecoderOptions(), new MemoryStream(jpeg)).Metadata.ExifProfile;
        if (fromJpeg != null && fromJpeg.TryGetValue(ExifTag.Orientation, out var orientation))
            profile.SetValue(ExifTag.Orientation, orientation.Value);
        return profile;
    }
}
