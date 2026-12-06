using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using PhSpectre.Services.Raw;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Services;

public static class ImageLoader
{
    public static Func<string, int, Image<Rgb24>?>? FastWorkingCopyDecoder { get; set; }

    public static MemoryStream LoadThumbnail(string path, int maxWidth, int maxHeight)
    {
        var opts = new DecoderOptions { TargetSize = new Size(maxWidth, maxHeight) };
        using var noDevelopment = RawDevelopment.Suppress();
        using var img = Image.Load<Rgb24>(opts, path);
        img.Mutate(ctx => ctx.AutoOrient().Resize(new ResizeOptions
        {
            Mode    = ResizeMode.Max,
            Size    = new Size(maxWidth, maxHeight),
            Sampler = KnownResamplers.Box
        }));
        var ms = new MemoryStream();
        img.SaveAsJpeg(ms, new JpegEncoder { Quality = 75 });
        ms.Position = 0;
        return ms;
    }

    public static Image<Rgb24> LoadWorkingCopy(string path, int maxDimension)
    {
        Image<Rgb24> img;
        bool usedFastPath = false;

        if (FastWorkingCopyDecoder?.Invoke(path, maxDimension) is { } fast)
        {
            fast.Metadata.ExifProfile = ReadExifProfileForOrientation(path);
            fast.Mutate(ctx => ctx.AutoOrient());
            img = fast;
            usedFastPath = true;
        }
        else
        {
            var info = Image.Identify(path);
            bool needsDownscale = info != null && Math.Max(info.Width, info.Height) > maxDimension;

            var opts = needsDownscale
                ? new DecoderOptions { TargetSize = new Size(maxDimension, maxDimension) }
                : new DecoderOptions();

            img = Image.Load<Rgb24>(opts, path);
            img.Mutate(ctx => ctx.AutoOrient());
        }

        if (Math.Max(img.Width, img.Height) > maxDimension)
            img.Mutate(ctx => ctx.Resize(new ResizeOptions
            {
                Mode    = ResizeMode.Max,
                Size    = new Size(maxDimension, maxDimension),
                Sampler = usedFastPath ? KnownResamplers.Box : KnownResamplers.Lanczos3
            }));

        return img;
    }

    public static int? ReadIso(string path)
    {
        try
        {
            using var noDevelopment = RawDevelopment.Suppress();
            var profile = ReadExifProfileForOrientation(path);
            if (profile != null && profile.TryGetValue(ExifTag.ISOSpeedRatings, out var iso) && iso.Value is { Length: > 0 } values && values[0] > 0)
                return values[0];
        }
        catch (Exception) { }
        return null;
    }

    private static ExifProfile? ReadExifProfileForOrientation(string path) =>
        HeifContainerReader.IsHeifFile(path)
            ? HeifContainerReader.TryReadExifProfile(path)
            : Image.Identify(path)?.Metadata.ExifProfile;
}
