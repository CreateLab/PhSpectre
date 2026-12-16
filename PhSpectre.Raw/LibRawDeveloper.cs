using PhSpectre.Rendering;
using PhSpectre.Services.Raw;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Raw;

public sealed unsafe class LibRawDeveloper(LibRawOptions? options = null) : IRawDeveloper
{
    // Raw development leaves two to three times the colour noise of the camera JPEG and the AI denoiser does not touch it.
    private const float ColorCleaning = 50f;

    private readonly LibRawOptions options = options ?? new LibRawOptions();

    public Size? Identify(Stream stream)
    {
        var buffer = ReadAll(stream);
        return buffer.Count == 0 ? null : LibRawWorker.Run(() => IdentifyNative(buffer));
    }

    public Image<Rgb24>? Develop(Stream stream, Size? targetSize)
    {
        var buffer = ReadAll(stream);
        return buffer.Count == 0 ? null : LibRawWorker.Run(() => DevelopNative(buffer, targetSize));
    }

    private static Size? IdentifyNative(ArraySegment<byte> buffer)
    {
        fixed (byte* data = &buffer.Array![buffer.Offset])
        {
            var code = LibRawNative.Identify(data, (nuint)buffer.Count, out var width, out var height);
            return code == 0 ? new Size(width, height) : null;
        }
    }

    private Image<Rgb24>? DevelopNative(ArraySegment<byte> buffer, Size? targetSize)
    {
        fixed (byte* data = &buffer.Array![buffer.Offset])
        {
            var size = (nuint)buffer.Count;
            if (LibRawNative.Identify(data, size, out var width, out var height) != 0) return null;

            var half = targetSize is { } target && UseHalf(width, height, target);
            var available = (options.AvailableMemory ?? RawMemoryBudget.DefaultAvailable)();
            if (!RawMemoryBudget.Fits(width, height, half, buffer.Count, available)) return null;

            var highQuality = !half && !options.Mobile;
            if (LibRawNative.Develop(data, size, half ? 1 : 0, highQuality ? 1 : 0, out var handle) != 0 || handle == IntPtr.Zero)
                return null;

            try
            {
                using var developed = ToRgb24(LibRawNative.Pixels(handle), LibRawNative.Width(handle), LibRawNative.Height(handle));
                return NoiseReduction.Apply(developed, 0f, ColorCleaning);
            }
            finally
            {
                LibRawNative.Release(handle);
            }
        }
    }

    private bool UseHalf(int width, int height, Size target) =>
        options.Mobile || (target.Width * 2 <= width && target.Height * 2 <= height);

    private static Image<Rgb24> ToRgb24(ushort* source, int width, int height)
    {
        var image = new Image<Rgb24>(width, height);
        image.ProcessPixelRows(accessor =>
        {
            var offset = 0;
            for (var y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++, offset += 3)
                    row[x] = new Rgb24(To8(source[offset]), To8(source[offset + 1]), To8(source[offset + 2]));
            }
        });
        return image;
    }

    private static byte To8(ushort value) => (byte)((value * 255 + 32767) / 65535);

    private static ArraySegment<byte> ReadAll(Stream stream)
    {
        if (stream is MemoryStream memory && memory.TryGetBuffer(out var segment)) return segment;
        using var copy = new MemoryStream();
        stream.Position = 0;
        stream.CopyTo(copy);
        return new ArraySegment<byte>(copy.ToArray());
    }
}
