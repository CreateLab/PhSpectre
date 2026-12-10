using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PhSpectre.Avalonia.Models;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.Services;

public sealed record AutomationOverride(Dictionary<string, double>? Values = null, string? Crop = null);

public sealed record AutomationApplied(string Source, IReadOnlyList<string> Photos);

public sealed record AutomationExportStatus(
    string State, double Progress, int Total, IReadOnlyList<string> Saved, IReadOnlyList<string> Failed, string? Error,
    AutomationSaveQueue? Queue = null);

public sealed partial class AppAutomation
{
    private sealed class ExportJob(int total)
    {
        public int Total { get; } = total;
        public readonly List<string> Saved = [];
        public readonly List<string> Failed = [];
        public string State = "running";
        public string? Error;
    }

    private ExportJob? _export;

    public async Task<AutomationApplied> ApplyToAll(IReadOnlyList<string>? photos, IReadOnlyDictionary<string, AutomationOverride>? perPhoto)
    {
        await OnUiAsync(Process.CheckAiDenoiseAsync);
        return await await OnUi(async () =>
        {
            RequirePhoto();
            var targets = PickFiles(photos);
            var overrides = new Dictionary<FileEntry, AutomationOverride>();
            foreach (var (name, change) in perPhoto ?? new Dictionary<string, AutomationOverride>())
            {
                var file = PickFiles([name])[0];
                if (!targets.Contains(file)) throw new InvalidOperationException($"'{name}' is in perPhoto but not in photos.");
                WithValues(new PhotoAdjust(), change.Values, change.Crop);
                overrides[file] = change;
            }
            var source = main.SelectedFile!.FileName;
            await Process.ApplyCurrentEditAsync(targets, (file, adjust) =>
                overrides.TryGetValue(file, out var o) ? WithValues(adjust, o.Values, o.Crop).Normalized() : adjust);
            return new AutomationApplied(source, targets.Select(f => f.FileName).ToList());
        });
    }

    public async Task<AutomationExportStatus> StartBatchExport(IReadOnlyList<string>? photos, string? folder, string? size, int? quality)
    {
        var (preset, half) = ExportSize(size);
        return await OnUi(() =>
        {
            RequirePhoto();
            if (Process.IsExporting) throw new InvalidOperationException("An export is already running.");
            var targets = PickFiles(photos);
            var directory = string.IsNullOrWhiteSpace(folder) ? Process.DefaultExportDir : Path.GetFullPath(folder);
            try { Directory.CreateDirectory(directory); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException($"Can't create the folder: {ex.Message}");
            }
            var job = _export = new ExportJob(targets.Count);
            _ = RunExport(job, directory, targets, (preset, half, quality is { } q ? Math.Clamp(q, 1, 100) : null));
            return Status(job);
        });
    }

    private async Task RunExport(ExportJob job, string directory, IReadOnlyList<FileEntry> targets,
        (PhSpectre.Rendering.ExportPreset Preset, bool Half, int? Quality) size)
    {
        try
        {
            await Process.ExportAllAsync(directory, null, targets, size, (file, path, error) =>
            {
                if (path != null) job.Saved.Add(path);
                else job.Failed.Add($"{file.FileName}: {error}");
            });
            int handled = job.Saved.Count + job.Failed.Count;
            job.State = handled < job.Total ? "cancelled" : job.Saved.Count == 0 ? "failed" : "done";
            if (job.State != "done") job.Error = Process.ExportStatus;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("Batch export failed", ex);
            job.Error = ex.Message;
            job.State = "failed";
        }
    }

    public async Task<AutomationExportStatus> GetExportStatus(bool wait = false)
    {
        if (wait) await Task.WhenAny(await OnUi(() => _saving), Task.Delay(MaxSaveWait));
        return await OnUi(() =>
            (_export is { } job ? Status(job) : new AutomationExportStatus("idle", 0, 0, [], [], null)) with { Queue = SaveQueue() });
    }

    public Task<AutomationExportStatus> CancelExport() => OnUi(() =>
    {
        if (_export is not { State: "running" } job) throw new InvalidOperationException("No batch export is running.");
        Process.CancelExportCommand.Execute(null);
        return Status(job);
    });

    private AutomationExportStatus Status(ExportJob job)
    {
        double progress = job.State == "running" ? Process.ExportProgress : (double)(job.Saved.Count + job.Failed.Count) / job.Total;
        return new(job.State, Math.Round(progress, 3), job.Total, job.Saved.ToList(), job.Failed.ToList(), job.Error);
    }

    private IReadOnlyList<FileEntry> PickFiles(IReadOnlyList<string>? names)
    {
        if (names == null)
            return Settings.PhotosProvider?.Invoke().ToList() is { Count: > 0 } shown ? shown : throw new InvalidOperationException("No folder is open.");
        if (names.Count == 0) throw new InvalidOperationException("The photo list is empty; omit it to take all photos.");
        return names.Select(n => main.Files.FirstOrDefault(f => string.Equals(f.FileName, n, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Photo '{n}' not found. Use get_state to see the list.")).Distinct().ToList();
    }
}
