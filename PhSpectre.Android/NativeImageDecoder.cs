using System;
using System.Runtime.InteropServices;
using Android.Graphics;
using PhSpectre.Services.Raw;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Android;

internal static class NativeImageDecoder
{
    public static Image<Rgb24>? TryDecodeWorkingCopy(string path, int maxDimension)
    {
        if (RawImageFormat.IsRawPath(path)) return null;
        try
        {
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeFile(path, bounds);
            int srcW = bounds.OutWidth;
            int srcH = bounds.OutHeight;
            if (srcW <= 0 || srcH <= 0) return null;

            int sampleSize = 1;
            while (srcW / (sampleSize * 2) >= maxDimension && srcH / (sampleSize * 2) >= maxDimension)
                sampleSize *= 2;

            var decodeOptions = new BitmapFactory.Options
            {
                InSampleSize = sampleSize,
                InPreferredConfig = Bitmap.Config.Argb8888,
            };
            using var bitmap = BitmapFactory.DecodeFile(path, decodeOptions);
            if (bitmap == null) return null;

            // Not CopyPixelsToBuffer: a wrapped managed array is copied across JNI and stays black.
            int w = bitmap.Width, h = bitmap.Height;
            var argb = new int[w * h];
            bitmap.GetPixels(argb, 0, w, 0, 0, w, h);

            using var bgra = Image.LoadPixelData<Bgra32>(MemoryMarshal.AsBytes<int>(argb), w, h);

            if (Math.Max(w, h) > maxDimension)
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
}
