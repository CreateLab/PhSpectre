using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PhSpectre.Rendering;
using PhSpectre.Services;
using PhSpectre.Services.Raw;

namespace PhSpectre.Avalonia.Services;

public static class QualityRanker
{
    private const int WorkSide = 1024;
    private const int Parallelism = 3;
    private static readonly ConcurrentDictionary<(string Path, long Ticks, long Length), QualityScore> Cache = new();

    public static async Task ScoreAsync(IReadOnlyList<string> paths, Action<string, QualityScore?> done, CancellationToken token)
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = token };
        await Parallel.ForEachAsync(paths, options, async (path, ct) =>
        {
            var score = await Task.Run(() => Score(path), ct);
            done(path, score);
        });
    }

    private static QualityScore? Score(string path)
    {
        try
        {
            var info = new FileInfo(path);
            var key = (path, info.LastWriteTimeUtc.Ticks, info.Length);
            if (Cache.TryGetValue(key, out var cached)) return cached;
            using var noDevelopment = RawDevelopment.Suppress();
            using var image = ImageLoader.LoadWorkingCopy(path, WorkSide);
            var score = PhotoQuality.Score(image, ImageLoader.ReadIso(path));
            Cache[key] = score;
            return score;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
