using System.Threading.Tasks;
using global::Avalonia.Media.Imaging;
using global::Avalonia.Platform;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Avalonia.Services;

internal static class Bitmaps
{
    // Frees a bitmap the screen has let go of without waiting for the garbage collector. Bindings are updated by the
    // time the job runs, and a frame still being drawn holds its own reference.
    public static void Retire(Bitmap? old, params Bitmap?[] stillUsed)
    {
        if (old == null || System.Array.IndexOf(stillUsed, old) >= 0) return;
        global::Avalonia.Threading.Dispatcher.UIThread.Post(old.Dispose, global::Avalonia.Threading.DispatcherPriority.Background);
    }

    // Raw BGRA: no encode and decode on the way to the screen.
    public static unsafe WriteableBitmap From(Image<Rgb24> img)
    {
        int w = img.Width, h = img.Height;
        var wb = new WriteableBitmap(new global::Avalonia.PixelSize(w, h), new global::Avalonia.Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var fb = wb.Lock();
        byte* basePtr = (byte*)fb.Address;
        int stride = fb.RowBytes;
        Parallel.For(0, h, y =>
        {
            var row = img.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span;
            byte* o = basePtr + (long)y * stride;
            for (int x = 0; x < row.Length; x++, o += 4)
            {
                o[0] = row[x].B; o[1] = row[x].G; o[2] = row[x].R; o[3] = 255;
            }
        });
        return wb;
    }
}
