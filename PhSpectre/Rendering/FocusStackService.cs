using PhSpectre.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;

namespace PhSpectre.Rendering;

public static class FocusStackService
{
    public static Task RenderAsync(
        IReadOnlyList<string> sourcePaths,
        string outputPath,
        FocusStackOptions options,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        if (sourcePaths.Count < 2)
            throw new ArgumentException("At least two frames are required.", nameof(sourcePaths));

        return Task.Run(() =>
        {
            using var stacked = FocusStacker.Stack(sourcePaths, options, progress, cancellationToken);
            ExportMetadata.Carry(sourcePaths[0], stacked);
            var temp = outputPath + ".tmp";
            try
            {
                stacked.SaveAsJpeg(temp, new JpegEncoder { Quality = 95 });
                File.Move(temp, outputPath, true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }, cancellationToken);
    }
}
