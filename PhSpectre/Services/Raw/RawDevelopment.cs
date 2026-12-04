using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Services.Raw;

public interface IRawDeveloper
{
    Size? Identify(Stream stream);

    Image<Rgb24>? Develop(Stream stream, Size? targetSize);
}

public static class RawDevelopment
{
    private const int MaxSide = 20000;

    private static IRawDeveloper? developer;
    private static volatile bool broken;
    private static readonly AsyncLocal<int> suppressed = new();

    public static bool Enabled { get; set; }

    public static bool IsAvailable => developer != null && !broken;

    public static void Use(IRawDeveloper? value)
    {
        developer = value;
        broken = false;
    }

    public static IDisposable Suppress()
    {
        suppressed.Value++;
        return new SuppressScope();
    }

    internal static Size? TryIdentify(Stream stream)
    {
        if (!IsActive || developer is not { } active) return null;
        try
        {
            stream.Position = 0;
            return active.Identify(stream) is { } size && IsPlausible(size) ? size : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Fail(ex);
            return null;
        }
    }

    internal static Image<Rgb24>? TryDevelop(Stream stream, Size? targetSize)
    {
        if (!IsActive || developer is not { } active) return null;
        Image<Rgb24>? image = null;
        try
        {
            stream.Position = 0;
            image = active.Develop(stream, targetSize);
            if (image != null && IsPlausible(image.Size)) return image;
            image?.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            image?.Dispose();
            Fail(ex);
            return null;
        }
    }

    private static bool IsActive => Enabled && !broken && suppressed.Value == 0;

    private static bool IsPlausible(Size size) =>
        size.Width is > 0 and <= MaxSide && size.Height is > 0 and <= MaxSide;

    private static void Fail(Exception ex)
    {
        if (IsNativeLoadFailure(ex)) broken = true;
    }

    private static bool IsNativeLoadFailure(Exception ex) => ex switch
    {
        DllNotFoundException or BadImageFormatException or EntryPointNotFoundException => true,
        TypeInitializationException { InnerException: { } inner } => IsNativeLoadFailure(inner),
        _ => false
    };

    private sealed class SuppressScope : IDisposable
    {
        private bool disposed;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            suppressed.Value--;
        }
    }
}
