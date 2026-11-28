using System;
using System.IO;
using System.Threading.Tasks;
using global::Avalonia;
using global::Avalonia.Media.Imaging;
using global::Avalonia.Platform;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Avalonia.Services;

// Full-size decode for export. ImageSharp's JPEG decoder is very slow on phones, so Skia is tried first. The result
// is an upright Rgb24 image.
internal static class FastDecode
{
    public static Image<Rgb24> LoadUpright(string path)
    {
        try
        {
            var fast = TryNative(path);
            if (fast != null) return fast;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("Native decode failed, using the managed decoder", ex);
        }
        var img = Image.Load<Rgb24>(path);
        img.Mutate(x => x.AutoOrient());
        return img;
    }

    private static Image<Rgb24>? TryNative(string path)
    {
        var info = Image.Identify(path);
        ushort orientation = 1;
        if (info.Metadata.ExifProfile is { } exif && exif.TryGetValue(ExifTag.Orientation, out var o)) orientation = o.Value;

        var img = Decode(path);
        if (img == null) return null;
        try
        {
            // Swapped sides mean Skia already applied the EXIF rotation.
            bool swapped = (img.Width != info.Width || img.Height != info.Height) && img.Width == info.Height && img.Height == info.Width;
            if (!swapped && orientation > 1) ApplyOrientation(img, orientation);
            return img;
        }
        catch
        {
            img.Dispose();
            throw;
        }
    }

    // Rows are copied out in strips: a second full-size buffer would not fit well into a phone's memory. The Skia
    // bitmap is gone before the picture is turned.
    private static Image<Rgb24>? Decode(string path)
    {
        const int Strip = 256;
        using var stream = File.OpenRead(path);
        using var bmp = new Bitmap(stream);
        int w = bmp.PixelSize.Width, h = bmp.PixelSize.Height;
        if (w <= 0 || h <= 0) return null;

        // Channel order depends on the platform's Skia colour type.
        bool bgra = bmp.Format is { } f && f == PixelFormat.Bgra8888;
        if (!bgra && !(bmp.Format is { } f2 && f2 == PixelFormat.Rgba8888)) return null;
        int stride = w * 4;
        var buf = new byte[stride * Math.Min(Strip, h)];
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(buf, System.Runtime.InteropServices.GCHandleType.Pinned);
        var img = new Image<Rgb24>(w, h);
        try
        {
            int ri = bgra ? 2 : 0, bi = bgra ? 0 : 2;
            for (int top = 0; top < h; top += Strip)
            {
                int rows = Math.Min(Strip, h - top);
                bmp.CopyPixels(new PixelRect(0, top, w, rows), handle.AddrOfPinnedObject(), buf.Length, stride);
                int first = top;
                Parallel.For(0, rows, y =>
                {
                    var row = img.Frames.RootFrame.DangerousGetPixelRowMemory(first + y).Span;
                    int o = y * stride;
                    for (int x = 0; x < row.Length; x++, o += 4)
                        row[x] = new Rgb24(buf[o + ri], buf[o + 1], buf[o + bi]);
                });
            }
            return img;
        }
        catch
        {
            img.Dispose();
            throw;
        }
        finally { handle.Free(); }
    }

    private static void ApplyOrientation(Image<Rgb24> img, ushort o)
    {
        img.Mutate(x =>
        {
            switch (o)
            {
                case 2: x.Flip(FlipMode.Horizontal); break;
                case 3: x.Rotate(RotateMode.Rotate180); break;
                case 4: x.Flip(FlipMode.Vertical); break;
                case 5: x.Rotate(RotateMode.Rotate90).Flip(FlipMode.Horizontal); break;
                case 6: x.Rotate(RotateMode.Rotate90); break;
                case 7: x.Rotate(RotateMode.Rotate270).Flip(FlipMode.Horizontal); break;
                case 8: x.Rotate(RotateMode.Rotate270); break;
            }
        });
    }
}
