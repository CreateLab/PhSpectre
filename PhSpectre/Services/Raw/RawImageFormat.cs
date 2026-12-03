using System.Diagnostics.CodeAnalysis;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Tiff;

namespace PhSpectre.Services.Raw;

public sealed class RawImageFormat : IImageFormat
{
    public static readonly RawImageFormat Instance = new();

    public static readonly string[] Extensions =
    [
        "cr2", "cr3", "crw", "nef", "nrw", "arw", "sr2", "srf", "raf", "dng", "orf", "rw2",
        "pef", "srw", "3fr", "rwl", "erf", "mrw", "kdc", "x3f", "iiq", "mef", "mos"
    ];

    private RawImageFormat() { }

    public string Name => "RAW";
    public string DefaultMimeType => "image/x-raw";
    public IEnumerable<string> MimeTypes => ["image/x-raw"];
    public IEnumerable<string> FileExtensions => Extensions;

    public static bool IsRawPath(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Length > 1 && Extensions.Contains(ext[1..], StringComparer.OrdinalIgnoreCase);
    }
}

public sealed class RawFormatDetector : IImageFormatDetector
{
    public int HeaderSize => RawSignature.HeaderSize;

    public bool TryDetectFormat(ReadOnlySpan<byte> header, [NotNullWhen(true)] out IImageFormat? format)
    {
        if (RawSignature.IsRaw(header))
        {
            format = RawImageFormat.Instance;
            return true;
        }
        if (RawSignature.IsPlainTiff(header))
        {
            format = TiffFormat.Instance;
            return true;
        }
        format = null;
        return false;
    }
}
