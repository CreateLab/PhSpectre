using System.Diagnostics.CodeAnalysis;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;

namespace PhSpectre.Services;

public sealed class HeifImageFormat : IImageFormat
{
    public static readonly HeifImageFormat Instance = new();

    private HeifImageFormat() { }

    public string Name => "HEIF";
    public string DefaultMimeType => "image/heif";
    public IEnumerable<string> MimeTypes => ["image/heif", "image/heic"];
    public IEnumerable<string> FileExtensions => ["heif", "heic", "hif"];

    public static void Register(IImageDecoder decoder, Configuration? configuration = null)
    {
        var formats = (configuration ?? Configuration.Default).ImageFormatsManager;
        formats.AddImageFormat(Instance);
        formats.AddImageFormatDetector(new HeifFormatDetector());
        formats.SetDecoder(Instance, decoder);
    }
}

public sealed class HeifFormatDetector : IImageFormatDetector
{
    public int HeaderSize => 12;

    public bool TryDetectFormat(ReadOnlySpan<byte> header, [NotNullWhen(true)] out IImageFormat? format)
    {
        format = HeifContainerReader.IsHeif(header) ? HeifImageFormat.Instance : null;
        return format != null;
    }
}
