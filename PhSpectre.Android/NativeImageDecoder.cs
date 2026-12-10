using System;
using System.Runtime.InteropServices;
using Android.Graphics;
using PhSpectre.Services;
using PhSpectre.Services.Raw;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Android;

internal static class NativeImageDecoder
{
    public static Image<Rgb24>? TryDecodeWorkingCopy(string path, int maxDimension)
    {
        // HEIF goes through HeifBitmapDecoder; here ImageLoader would rotate it a second time.
        if (RawImageFormat.IsRawPath(path) || HeifContainerReader.IsHeifFile(path)) return null;
        try
        {
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeFile(path, bounds);
            int srcW = bounds.OutWidth;
            int srcH = bounds.OutHeight;
            if (srcW <= 0 || srcH <= 0) return null;

            var decodeOptions = new BitmapFactory.Options
            {
                InSampleSize = SampleSize(srcW, srcH, maxDimension),
                InPreferredConfig = Bitmap.Config.Argb8888,
            };
            using var bitmap = BitmapFactory.DecodeFile(path, decodeOptions);
            if (bitmap == null) return null;

            using var bgra = ToImage(bitmap);

            if (Math.Max(bgra.Width, bgra.Height) > maxDimension)
                bgra.Mutate(ctx => ctx.Resize(new ResizeOptions
                {
                    Mode    = ResizeMode.Max,
                    Size    = new Size(maxDimension, maxDimension),
                    Sampler = KnownResamplers.Box
                }));

            return bgra.CloneAs<Rgb24>();
        }
        catch
        {
            return null;
        }
    }

    internal static int SampleSize(int width, int height, int maxDimension)
    {
        int sampleSize = 1;
        while (width / (sampleSize * 2) >= maxDimension && height / (sampleSize * 2) >= maxDimension)
            sampleSize *= 2;
        return sampleSize;
    }

    internal static Image<Bgra32> ToImage(Bitmap bitmap)
    {
        // Not CopyPixelsToBuffer: a wrapped managed array is copied across JNI and stays black.
        int w = bitmap.Width, h = bitmap.Height;
        var argb = new int[w * h];
        bitmap.GetPixels(argb, 0, w, 0, 0, w, h);
        return Image.LoadPixelData<Bgra32>(MemoryMarshal.AsBytes<int>(argb), w, h);
    }
}
