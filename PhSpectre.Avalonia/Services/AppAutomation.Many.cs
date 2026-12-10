using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PhSpectre.Avalonia.Models;

namespace PhSpectre.Avalonia.Services;

public sealed record AutomationPhotoCheck(string Photo, AutomationCheck? Check, string? Error);

public sealed record AutomationPhotoAnalysis(string Photo, AutomationAnalysis? Analysis, string? Error);

public sealed partial class AppAutomation
{
    public const int MaxAtOnce = 10;
    private const int CheckSide = 1600;

    public async Task<IReadOnlyList<AutomationPhotoCheck>> CheckMany(IReadOnlyList<string> photos)
    {
        await Settle();
        var (files, renders) = await await OnUi(async () =>
        {
            var files = SomeFiles(photos);
            return (files, await Process.PrepareEditedAsync(files, CheckSide));
        });
        return await Several(files.Zip(renders).ToList(), pair =>
        {
            try
            {
                using var image = pair.Second();
                return new AutomationPhotoCheck(pair.First.FileName, CheckOf(image), null);
            }
            catch (Exception ex)
            {
                AppLogger.LogError($"Check failed: {pair.First.FileName}", ex);
                return new AutomationPhotoCheck(pair.First.FileName, null, ex.Message);
            }
        });
    }

    public async Task<IReadOnlyList<AutomationPhotoAnalysis>> AnalyzeMany(IReadOnlyList<string> photos)
    {
        await OnUiAsync(Process.CheckAiDenoiseAsync);
        var (files, ai) = await OnUi(() => (SomeFiles(photos), Process.ShowAiDenoise));
        return await Several(files, file =>
        {
            try
            {
                using var photo = FastDecode.LoadUpright(file.FullPath);
                var noise = NoiseOf(photo, PhSpectre.Services.ImageLoader.ReadIso(file.FullPath), ai, 1);
                return new AutomationPhotoAnalysis(file.FileName,
                    AnalysisOf(photo, file.FullPath, file.FileName, noise with { Advice = "" }), null);
            }
            catch (Exception ex)
            {
                AppLogger.LogError($"Analysis failed: {file.FileName}", ex);
                return new AutomationPhotoAnalysis(file.FileName, null, ex.Message);
            }
        });
    }

    private IReadOnlyList<FileEntry> SomeFiles(IReadOnlyList<string> photos)
    {
        if (photos is not { Count: > 0 and <= MaxAtOnce })
            throw new InvalidOperationException($"Pass 1..{MaxAtOnce} file names.");
        return PickFiles(photos);
    }

    private static async Task<IReadOnlyList<TResult>> Several<T, TResult>(IReadOnlyList<T> items, Func<T, TResult> work)
    {
        using var gate = new SemaphoreSlim(Math.Clamp(Environment.ProcessorCount / 4, 2, 4));
        return await Task.WhenAll(items.Select(async item =>
        {
            await gate.WaitAsync();
            try { return await Task.Run(() => work(item)); }
            finally { gate.Release(); }
        }));
    }
}
