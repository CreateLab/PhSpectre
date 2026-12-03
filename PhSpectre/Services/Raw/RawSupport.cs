using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Pbm;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Qoi;
using SixLabors.ImageSharp.Formats.Tga;
using SixLabors.ImageSharp.Formats.Webp;

namespace PhSpectre.Services.Raw;

public static class RawSupport
{
    // Rebuilds the detector list so RAW beats the TIFF detector: call it before other format registrations.
    public static void Register(Configuration? configuration = null)
    {
        var config = configuration ?? Configuration.Default;
        config.ImageFormatsManager.ClearImageFormatDetectors();
        new JpegConfigurationModule().Configure(config);
        new PngConfigurationModule().Configure(config);
        new GifConfigurationModule().Configure(config);
        new BmpConfigurationModule().Configure(config);
        new WebpConfigurationModule().Configure(config);
        new TgaConfigurationModule().Configure(config);
        new PbmConfigurationModule().Configure(config);
        new QoiConfigurationModule().Configure(config);

        config.ImageFormatsManager.AddImageFormat(RawImageFormat.Instance);
        config.ImageFormatsManager.AddImageFormatDetector(new RawFormatDetector());
        config.ImageFormatsManager.SetDecoder(RawImageFormat.Instance, RawDecoder.Instance);
    }
}
