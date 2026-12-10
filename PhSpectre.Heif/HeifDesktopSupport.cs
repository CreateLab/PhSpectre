using PhSpectre.Services;
using SixLabors.ImageSharp;

namespace PhSpectre.Heif;

public static class HeifDesktopSupport
{
    public static void Register(Configuration? configuration = null) =>
        HeifImageFormat.Register(OperatingSystem.IsMacOS() ? MacHeifDecoder.Instance : HeifPixelDecoder.Instance, configuration);
}
