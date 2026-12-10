using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PhSpectre.Avalonia.ViewModels;

namespace PhSpectre.Avalonia.Services;

public sealed record AutomationSaveQueue(int Waiting, int Saved, IReadOnlyList<string> Failed);

public sealed partial class AppAutomation
{
    private static readonly TimeSpan MaxSaveWait = TimeSpan.FromSeconds(90);

    private readonly List<string> _pendingSaves = [];
    private readonly List<string> _failedSaves = [];
    private Task _saving = Task.CompletedTask;
    private int _saved;

    public async Task<string> Export(string? path, string? size = null, int? quality = null, bool wait = false)
    {
        var (preset, half) = ExportSize(size);
        await Settle();
        var (target, done) = await OnUi(() =>
        {
            RequirePhoto();
            var source = Process.LoadedPath!;
            var target = !string.IsNullOrWhiteSpace(path)
                ? Path.GetFullPath(path)
                : PhSpectre.Services.SafeFiles.Unused(Process.DefaultExportDir, Process.SuggestedExportName,
                    _pendingSaves.ToHashSet(), avoidExisting: true);
            if (string.Equals(target, Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Pick a different file name: the original is never overwritten.");
            try { Directory.CreateDirectory(Path.GetDirectoryName(target)!); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException($"Can't create the folder: {ex.Message}");
            }
            var plan = Process.PlanExport(source, target, (preset, half, quality is { } q ? Math.Clamp(q, 1, 100) : null));
            _pendingSaves.Add(target);
            Settings.McpSaving = _pendingSaves.Count;
            var done = Save(_saving, plan, target);
            _saving = done;
            return (target, done);
        });
        if (wait && await done is { } error) throw new InvalidOperationException(error);
        return target;
    }

    private async Task<string?> Save(Task before, ProcessViewModel.ExportPlan plan, string target)
    {
        await before;
        try
        {
            await Task.Run(() => plan.Write(null, default));
            _saved++;
            return null;
        }
        catch (Exception ex)
        {
            AppLogger.LogError($"Export failed: {target}", ex);
            _failedSaves.Add($"{target}: {ex.Message}");
            return ex.Message;
        }
        finally
        {
            _pendingSaves.Remove(target);
            Settings.McpSaving = _pendingSaves.Count;
        }
    }

    private AutomationSaveQueue SaveQueue() => new(_pendingSaves.Count, _saved, _failedSaves.ToList());
}
