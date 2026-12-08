using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::Avalonia.Threading;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.Services;

public sealed record AutomationStackStatus(
    string State, double Progress, int Frames, double ElapsedSeconds, string? Result, string? Error, int From = 0, int To = 0);

public sealed partial class AppAutomation
{
    private sealed class StackJob(int frames, CancellationTokenSource cts)
    {
        public readonly Stopwatch Clock = Stopwatch.StartNew();
        public readonly CancellationTokenSource Cts = cts;
        public int Frames { get; } = frames;
        public int From, To;
        public volatile string State = "running";
        public double Progress;
        public string? Result, Error;
    }

    private StackJob? _stack;

    public async Task<AutomationStackStatus> StartFocusStack(int? from, int? to, int? strength, int? radius, bool align, bool auto = false, double? keep = null)
    {
        if (strength is < 1 or > 64) throw new InvalidOperationException("strength must be 1..64.");
        if (radius is < 1 or > 12) throw new InvalidOperationException("radius must be 1..12.");
        if (keep is < 0.05 or > 1) throw new InvalidOperationException("keep must be 0.05..1.");
        if (_stack is { State: "running" }) throw new InvalidOperationException("A focus stack is already running. Poll get_stack_status or call cancel_focus_stack.");
        if (auto)
        {
            var count = await OnUi(() =>
            {
                EnsureEditing();
                if (main.Files.Count == 0) throw new InvalidOperationException("No folder is open. Use open_folder first.");
                if (main.IsRanking) throw new InvalidOperationException("Ranking is already running.");
                return main.Files.Count;
            });
            if (!await Dispatcher.UIThread.InvokeAsync(main.RankByQualityAsync))
                throw new InvalidOperationException("Measuring the frames was cancelled.");
            (from, to) = await OnUi(() =>
            {
                main.SortByName();
                var picked = StackFrameRange.Auto(main.Files.Select(f => f.Quality?.Sharpness).ToList(), from ?? 1, to ?? count, keep ?? 0.6);
                return picked.From == picked.To ? (from, to) : ((int?)picked.From, (int?)picked.To);
            });
        }

        var (paths, output) = await OnUi(() =>
        {
            EnsureEditing();
            if (main.Files.Count == 0) throw new InvalidOperationException("No folder is open. Use open_folder first.");
            if (_stack is { State: "running" }) throw new InvalidOperationException("A focus stack is already running. Poll get_stack_status or call cancel_focus_stack.");
            var picked = StackFrameRange.Pick(main.Files.Count, from, to).Select(i => main.Files[i].FullPath).ToList();
            if (from == null && to == null && picked.Count(p => !StackFrameRange.IsResultName(p)) >= 2)
                picked = picked.Where(p => !StackFrameRange.IsResultName(p)).ToList();
            var result = Path.Combine(Path.GetDirectoryName(picked[0])!, Path.GetFileNameWithoutExtension(picked[0]) + "_stack.jpg");
            _stack = new StackJob(picked.Count, new CancellationTokenSource()) { From = from ?? 1, To = to ?? main.Files.Count };
            return (picked, result);
        });

        var job = _stack!;
        var options = new FocusStackOptions(8000, strength ?? 24, radius ?? 3, align);
        _ = Task.Run(async () =>
        {
            try
            {
                var progress = new Progress<double>(p => job.Progress = p);
                await FocusStackService.RenderAsync(paths, output, options, progress, job.Cts.Token);
                job.Result = output;
                await OnUi(() =>
                {
                    main.LoadFolder(Path.GetDirectoryName(output)!);
                    main.SelectedFile = main.Files.FirstOrDefault(f => string.Equals(f.FullPath, output, StringComparison.OrdinalIgnoreCase));
                    Process.Refresh();
                });
                await WaitForPhoto();
                job.State = "done";
            }
            catch (OperationCanceledException)
            {
                job.State = "cancelled";
            }
            catch (Exception ex)
            {
                AppLogger.LogError("Focus stacking failed", ex);
                job.Error = ex.Message;
                job.State = "failed";
            }
            finally
            {
                job.Clock.Stop();
            }
        });
        return Status(job);
    }

    public AutomationStackStatus GetStackStatus() =>
        _stack is { } job ? Status(job) : new AutomationStackStatus("idle", 0, 0, 0, null, null);

    public AutomationStackStatus CancelFocusStack()
    {
        if (_stack is not { State: "running" } job) throw new InvalidOperationException("No focus stack is running.");
        job.Cts.Cancel();
        return Status(job);
    }

    private static AutomationStackStatus Status(StackJob job) =>
        new(job.State, Math.Round(job.Progress, 3), job.Frames, Math.Round(job.Clock.Elapsed.TotalSeconds, 1), job.Result, job.Error, job.From, job.To);
}
