using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PhSpectre.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Heif;

// macOS ships no libheif for us, but ImageIO reads HEIC itself.
[SupportedOSPlatform("macos")]
public sealed class MacHeifDecoder : ImageDecoder
{
    public static readonly MacHeifDecoder Instance = new();

    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string ImageIO = "/System/Library/Frameworks/ImageIO.framework/ImageIO";
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const uint NoneSkipLast = 5;
    private const int Int32Type = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct CGRect(double x, double y, double width, double height)
    {
        public double X = x, Y = y, Width = width, Height = height;
    }

    [DllImport(CoreFoundation)] private static extern IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, nint length);
    [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr value);
    [DllImport(CoreFoundation)] private static extern IntPtr CFNumberCreate(IntPtr allocator, int type, ref int value);
    [DllImport(CoreFoundation)] private static extern bool CFNumberGetValue(IntPtr number, int type, out int value);
    [DllImport(CoreFoundation)] private static extern IntPtr CFDictionaryGetValue(IntPtr dictionary, IntPtr key);
    [DllImport(CoreFoundation)]
    private static extern IntPtr CFDictionaryCreate(IntPtr allocator, IntPtr[] keys, IntPtr[] values, nint count, IntPtr keyCallbacks, IntPtr valueCallbacks);

    [DllImport(ImageIO)] private static extern IntPtr CGImageSourceCreateWithData(IntPtr data, IntPtr options);
    [DllImport(ImageIO)] private static extern IntPtr CGImageSourceCopyPropertiesAtIndex(IntPtr source, nint index, IntPtr options);
    [DllImport(ImageIO)] private static extern IntPtr CGImageSourceCreateThumbnailAtIndex(IntPtr source, nint index, IntPtr options);

    [DllImport(CoreGraphics)] private static extern IntPtr CGColorSpaceCreateWithName(IntPtr name);
    [DllImport(CoreGraphics)] private static extern void CGColorSpaceRelease(IntPtr space);
    [DllImport(CoreGraphics)]
    private static extern IntPtr CGBitmapContextCreate(IntPtr data, nint width, nint height, nint bitsPerComponent, nint bytesPerRow, IntPtr space, uint bitmapInfo);
    [DllImport(CoreGraphics)] private static extern void CGContextDrawImage(IntPtr context, CGRect rect, IntPtr image);
    [DllImport(CoreGraphics)] private static extern void CGContextRelease(IntPtr context);
    [DllImport(CoreGraphics)] private static extern void CGImageRelease(IntPtr image);

    private static readonly Lazy<Symbols> Loaded = new(() => new Symbols());

    private sealed class Symbols
    {
        public readonly IntPtr ThumbnailAlways, ThumbnailTransform, ThumbnailMaxSize, PixelWidth, PixelHeight, SrgbName, KeyCallbacks, ValueCallbacks, True;

        public Symbols()
        {
            var io = NativeLibrary.Load(ImageIO);
            var cf = NativeLibrary.Load(CoreFoundation);
            var cg = NativeLibrary.Load(CoreGraphics);
            IntPtr Read(IntPtr library, string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(library, name));
            ThumbnailAlways = Read(io, "kCGImageSourceCreateThumbnailFromImageAlways");
            ThumbnailTransform = Read(io, "kCGImageSourceCreateThumbnailWithTransform");
            ThumbnailMaxSize = Read(io, "kCGImageSourceThumbnailMaxPixelSize");
            PixelWidth = Read(io, "kCGImagePropertyPixelWidth");
            PixelHeight = Read(io, "kCGImagePropertyPixelHeight");
            SrgbName = Read(cg, "kCGColorSpaceSRGB");
            True = Read(cf, "kCFBooleanTrue");
            KeyCallbacks = NativeLibrary.GetExport(cf, "kCFTypeDictionaryKeyCallBacks");
            ValueCallbacks = NativeLibrary.GetExport(cf, "kCFTypeDictionaryValueCallBacks");
        }
    }

    protected override ImageInfo Identify(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
    {
        var data = ReadAll(stream);
        var (source, data0) = Open(data);
        try
        {
            var (width, height) = Size(source);
            var metadata = new SixLabors.ImageSharp.Metadata.ImageMetadata();
            if (Exif(data) is { } exif) metadata.ExifProfile = exif;
            return new ImageInfo(new PixelTypeInfo(24), new Size(width, height), metadata);
        }
        finally { CFRelease(source); CFRelease(data0); }
    }

    protected override Image<TPixel> Decode<TPixel>(DecoderOptions options, Stream stream, CancellationToken cancellationToken)
    {
        var bytes = ReadAll(stream);
        var symbols = Loaded.Value;
        var (source, data) = Open(bytes);
        IntPtr settings = IntPtr.Zero, image = IntPtr.Zero, space = IntPtr.Zero, context = IntPtr.Zero, buffer = IntPtr.Zero, maxNumber = IntPtr.Zero;
        try
        {
            var (width, height) = Size(source);
            int longest = Math.Max(width, height);
            maxNumber = CFNumberCreate(IntPtr.Zero, Int32Type, ref longest);
            settings = CFDictionaryCreate(IntPtr.Zero,
                [symbols.ThumbnailAlways, symbols.ThumbnailTransform, symbols.ThumbnailMaxSize],
                [symbols.True, symbols.True, maxNumber], 3, symbols.KeyCallbacks, symbols.ValueCallbacks);

            // The thumbnail call is the one that applies the rotation stored in the file, at full size.
            image = CGImageSourceCreateThumbnailAtIndex(source, 0, settings);
            if (image == IntPtr.Zero) throw new InvalidImageContentException("macOS could not decode this HEIC file.");

            int w = width, h = height;
            buffer = Marshal.AllocHGlobal(checked(w * h * 4));
            space = CGColorSpaceCreateWithName(symbols.SrgbName);
            context = CGBitmapContextCreate(buffer, w, h, 8, w * 4, space, NoneSkipLast);
            if (context == IntPtr.Zero) throw new InvalidImageContentException("macOS could not prepare the HEIC picture.");
            CGContextDrawImage(context, new CGRect(0, 0, w, h), image);

            return Pixels<TPixel>(buffer, w, h, Exif(bytes));
        }
        finally
        {
            if (context != IntPtr.Zero) CGContextRelease(context);
            if (space != IntPtr.Zero) CGColorSpaceRelease(space);
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            if (image != IntPtr.Zero) CGImageRelease(image);
            if (settings != IntPtr.Zero) CFRelease(settings);
            if (maxNumber != IntPtr.Zero) CFRelease(maxNumber);
            CFRelease(source);
            CFRelease(data);
        }
    }

    protected override Image Decode(DecoderOptions options, Stream stream, CancellationToken cancellationToken) =>
        Decode<Rgb24>(options, stream, cancellationToken);

    private static Image<TPixel> Pixels<TPixel>(IntPtr rgbx, int width, int height, ExifProfile? exif) where TPixel : unmanaged, IPixel<TPixel>
    {
        var packed = new byte[width * height * 3];
        var row = new byte[width * 4];
        for (int y = 0; y < height; y++)
        {
            Marshal.Copy(rgbx + y * width * 4, row, 0, row.Length);
            for (int x = 0; x < width; x++)
            {
                packed[(y * width + x) * 3] = row[x * 4];
                packed[(y * width + x) * 3 + 1] = row[x * 4 + 1];
                packed[(y * width + x) * 3 + 2] = row[x * 4 + 2];
            }
        }
        using var rgb = Image.LoadPixelData<Rgb24>(packed, width, height);
        if (exif != null) rgb.Metadata.ExifProfile = exif;
        return rgb.CloneAs<TPixel>();
    }

    private static (IntPtr Source, IntPtr Data) Open(byte[] bytes)
    {
        _ = Loaded.Value;
        var data = CFDataCreate(IntPtr.Zero, bytes, bytes.Length);
        var source = data == IntPtr.Zero ? IntPtr.Zero : CGImageSourceCreateWithData(data, IntPtr.Zero);
        if (source == IntPtr.Zero)
        {
            if (data != IntPtr.Zero) CFRelease(data);
            throw new InvalidImageContentException("macOS could not read this HEIC file.");
        }
        return (source, data);
    }

    private static (int Width, int Height) Size(IntPtr source)
    {
        var symbols = Loaded.Value;
        var properties = CGImageSourceCopyPropertiesAtIndex(source, 0, IntPtr.Zero);
        if (properties == IntPtr.Zero) throw new InvalidImageContentException("macOS could not read the HEIC size.");
        try
        {
            if (!CFNumberGetValue(CFDictionaryGetValue(properties, symbols.PixelWidth), Int32Type, out int width)
                || !CFNumberGetValue(CFDictionaryGetValue(properties, symbols.PixelHeight), Int32Type, out int height)
                || width < 1 || height < 1)
                throw new InvalidImageContentException("macOS could not read the HEIC size.");
            return (width, height);
        }
        finally { CFRelease(properties); }
    }

    // The pixels come out upright, so the metadata must not ask for a second rotation.
    private static ExifProfile? Exif(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var exif = HeifContainerReader.TryReadExifProfile(stream);
        exif?.SetValue(ExifTag.Orientation, (ushort)1);
        return exif;
    }

    private static byte[] ReadAll(Stream stream)
    {
        if (stream.CanSeek) stream.Position = 0;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
