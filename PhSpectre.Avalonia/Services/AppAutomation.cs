using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using global::Avalonia.Threading;
using PhSpectre.Avalonia.ViewModels;
using PhSpectre.ColorGrading;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.Services;

public sealed record AutomationState(
    string? Folder, IReadOnlyList<string> Photos, string? Selected, bool EditMode, bool PhotoLoaded,
    string? Look, double LookStrength, bool CanUndo, bool CanRedo, bool Exporting);

public sealed record AutomationLook(string Id, string Name, string Kind, string Category, bool Active);

public sealed record AutomationAdjustments(IReadOnlyDictionary<string, double> Values, string Crop, IReadOnlyList<string> CropChoices);

public sealed class AppAutomation(MainWindowViewModel main)
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(20);

    private sealed record Knob(string Name, double Min, double Max, Func<PhotoAdjust, float> Get, Func<PhotoAdjust, float, PhotoAdjust> Set);

    private static readonly Knob[] Knobs =
    [
        new("exposure", -PhotoAdjust.MaxExposure, PhotoAdjust.MaxExposure, a => a.Exposure, (a, v) => a with { Exposure = v }),
        new("contrast", -100, 100, a => a.Contrast, (a, v) => a with { Contrast = v }),
        new("highlights", -100, 100, a => a.Highlights, (a, v) => a with { Highlights = v }),
        new("shadows", -100, 100, a => a.Shadows, (a, v) => a with { Shadows = v }),
        new("whites", -100, 100, a => a.Whites, (a, v) => a with { Whites = v }),
        new("blacks", -100, 100, a => a.Blacks, (a, v) => a with { Blacks = v }),
        new("saturation", -100, 100, a => a.Saturation, (a, v) => a with { Saturation = v }),
        new("vibrance", -100, 100, a => a.Vibrance, (a, v) => a with { Vibrance = v }),
        new("temperature", -100, 100, a => a.Temperature, (a, v) => a with { Temperature = v }),
        new("tint", -100, 100, a => a.Tint, (a, v) => a with { Tint = v }),
        new("sharpness", 0, 100, a => a.Sharpness, (a, v) => a with { Sharpness = v }),
        new("vignette", -100, 100, a => a.Vignette, (a, v) => a with { Vignette = v }),
        new("grain", 0, 100, a => a.Grain, (a, v) => a with { Grain = v }),
        new("glow", 0, 100, a => a.Glow, (a, v) => a with { Glow = v }),
        new("halation", 0, 100, a => a.Halation, (a, v) => a with { Halation = v }),
        new("noise_luma", 0, 100, a => a.NoiseLuma, (a, v) => a with { NoiseLuma = v }),
        new("noise_color", 0, 100, a => a.NoiseColor, (a, v) => a with { NoiseColor = v }),
        new("straighten", -PhotoAdjust.MaxStraighten, PhotoAdjust.MaxStraighten, a => a.Straighten, (a, v) => a with { Straighten = v }),
        new("zoom", 1, PhotoAdjust.MaxZoom, a => a.Zoom, (a, v) => a with { Zoom = v }),
    ];

    public static IReadOnlyList<string> AdjustmentNames { get; } = Knobs.Select(k => k.Name).ToList();

    private SettingsViewModel Settings => main.Settings;
    private ProcessViewModel Process => main.Settings.Process;

    private static Task<T> OnUi<T>(Func<T> work) => Dispatcher.UIThread.InvokeAsync(work).GetTask();
    private static Task OnUiAsync(Func<Task> work) => Dispatcher.UIThread.InvokeAsync(work);
    private static Task OnUi(Action work) => Dispatcher.UIThread.InvokeAsync(work).GetTask();

    public Task<AutomationState> GetState() => OnUi(State);

    private AutomationState State()
    {
        var p = Process;
        var active = p.Items.FirstOrDefault(i => i.IsActive && i.Entry.Kind != GradeKind.Look) ?? p.Items.FirstOrDefault(i => i.IsActive);
        return new AutomationState(
            main.Files.Count == 0 ? null : Path.GetDirectoryName(main.Files[0].FullPath),
            main.Files.Select(f => f.FileName).ToList(),
            main.SelectedFile?.FileName,
            Settings.IsProcessMode,
            p.HasPhoto,
            active?.Name,
            active == null ? 0 : p.Amount,
            p.CanUndo, p.CanRedo, p.IsExporting);
    }

    public async Task<AutomationState> OpenFolder(string path)
    {
        if (!Directory.Exists(path)) throw new InvalidOperationException($"Folder not found: {path}");
        await OnUi(() => { EnsureEditing(); main.LoadFolder(path); });
        await WaitForPhoto();
        return await GetState();
    }

    public async Task<AutomationState> SelectPhoto(string? name, int? index)
    {
        await OnUi(() =>
        {
            EnsureEditing();
            var files = main.Files;
            if (files.Count == 0) throw new InvalidOperationException("No folder is open.");
            var file = name != null
                ? files.FirstOrDefault(f => string.Equals(f.FileName, name, StringComparison.OrdinalIgnoreCase))
                : index is >= 1 && index <= files.Count ? files[index.Value - 1] : null;
            if (file == null) throw new InvalidOperationException("Photo not found. Use get_state to see the list; index is 1-based.");
            main.SelectedFile = file;
            Process.Refresh();
        });
        await WaitForPhoto();
        return await GetState();
    }

    public Task<AutomationAdjustments> GetAdjustments() => OnUi(() =>
    {
        RequirePhoto();
        return Snapshot();
    });

    public Task<AutomationAdjustments> SetAdjustments(IReadOnlyDictionary<string, double>? values, string? crop, int? rotateQuarters, bool reset)
    {
        return OnUi(() =>
        {
            RequirePhoto();
            var adjust = Process.Adjust;
            var next = reset
                ? adjust.Value with
                {
                    Exposure = 0, Contrast = 0, Highlights = 0, Shadows = 0, Whites = 0, Blacks = 0, Saturation = 0, Vibrance = 0,
                    Temperature = 0, Tint = 0, Sharpness = 0, Vignette = 0, Grain = 0, Glow = 0, Halation = 0, NoiseLuma = 0, NoiseColor = 0,
                    Straighten = 0, Zoom = 1,
                }
                : adjust.Value;
            if (values != null)
                foreach (var (key, value) in values)
                {
                    var knob = Knobs.FirstOrDefault(k => string.Equals(k.Name, key, StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidOperationException($"Unknown adjustment '{key}'. Known: {string.Join(", ", AdjustmentNames)}.");
                    if (!double.IsFinite(value)) throw new InvalidOperationException($"'{key}' must be a finite number.");
                    next = knob.Set(next, (float)Math.Clamp(value, knob.Min, knob.Max));
                }
            if (rotateQuarters is { } q) next = next with { Quarter = ((q % 4) + 4) % 4, PanX = 0, PanY = 0 };
            if (crop != null)
            {
                var choice = PhotoAdjust.CropChoices.FirstOrDefault(c => string.Equals(c.Label, crop, StringComparison.OrdinalIgnoreCase));
                if (choice.Label == null) throw new InvalidOperationException($"Unknown crop '{crop}'. Known: {string.Join(", ", PhotoAdjust.CropChoices.Select(c => c.Label))}.");
                next = next with { Aspect = choice.Ratio };
            }
            adjust.Apply(next.Normalized(), geometry: crop != null || rotateQuarters != null || values?.Keys.Any(k => k is "straighten" or "zoom") == true);
            return Snapshot();
        });
    }

    private AutomationAdjustments Snapshot()
    {
        var a = Process.Adjust.Value.Normalized();
        var crop = PhotoAdjust.CropChoices.FirstOrDefault(c => c.Ratio == a.Aspect).Label ?? "Original";
        return new(Knobs.ToDictionary(k => k.Name, k => Math.Round((double)k.Get(a), 2)), crop,
            PhotoAdjust.CropChoices.Select(c => c.Label).ToList());
    }

    public Task<IReadOnlyList<AutomationLook>> ListLooks() => OnUi<IReadOnlyList<AutomationLook>>(() =>
    {
        RequirePhoto();
        return Process.Items.Select(i => new AutomationLook(i.Entry.Id, i.Name, i.Entry.Kind.ToString(), i.Detail, i.IsActive)).ToList();
    });

    public Task<AutomationState> ApplyLook(string look, double? strength) => OnUi(() =>
    {
        RequirePhoto();
        var matches = Process.Items.Where(i => i.Entry.Id == look).ToList();
        if (matches.Count == 0) matches = Process.Items.Where(i => string.Equals(i.Name, look, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) throw new InvalidOperationException($"Look '{look}' not found. Use list_looks.");
        if (matches.Count > 1) throw new InvalidOperationException($"'{look}' is ambiguous; pass the id from list_looks.");
        var item = matches[0];
        if (!item.IsActive) Process.UseItemCommand.Execute(item);
        if (!item.IsActive) throw new InvalidOperationException(Process.ImportStatus is { Length: > 0 } s ? s : $"Look '{look}' could not be applied.");
        if (strength is { } v) Process.Amount = v;
        return State();
    });

    public Task<AutomationState> ClearLook() => OnUi(() =>
    {
        RequirePhoto();
        Process.ClearLookCommand.Execute(null);
        return State();
    });

    public Task<AutomationState> Undo() => OnUi(() =>
    {
        RequirePhoto();
        if (Process.UndoCommand.CanExecute(null)) Process.UndoCommand.Execute(null);
        return State();
    });

    public Task<AutomationState> Redo() => OnUi(() =>
    {
        RequirePhoto();
        if (Process.RedoCommand.CanExecute(null)) Process.RedoCommand.Execute(null);
        return State();
    });

    public async Task<string> Export(string? path)
    {
        var target = await OnUi(() =>
        {
            RequirePhoto();
            if (Process.IsExporting) throw new InvalidOperationException("An export is already running.");
            if (!string.IsNullOrWhiteSpace(path)) return Path.GetFullPath(path);
            return PhSpectre.Services.SafeFiles.Unused(Process.DefaultExportDir, Process.SuggestedExportName, new HashSet<string>(), avoidExisting: true);
        });
        var directory = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        await OnUiAsync(() => Process.ExportAsync(target));
        if (!File.Exists(target))
            throw new InvalidOperationException(await OnUi(() => Process.ExportStatus is { Length: > 0 } s ? s : "Export failed."));
        return target;
    }

    public Task<byte[]> Preview() => OnUi(() =>
    {
        RequirePhoto();
        var bitmap = Process.Graded ?? Process.Original ?? throw new InvalidOperationException("Nothing to show yet.");
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return stream.ToArray();
    });

    private void EnsureEditing()
    {
        if (Settings.IsCameraMode) throw new InvalidOperationException("Switch the app out of camera mode first.");
        if (!Settings.IsEditMode) throw new InvalidOperationException("Switch the app to the photo editor (not collage) first.");
        if (Settings.EditTab != 0) Settings.EditTab = 0;
    }

    private void RequirePhoto()
    {
        EnsureEditing();
        if (!Process.HasPhoto) throw new InvalidOperationException(Process.HasError ? Process.ErrorText : "No photo is open. Use open_folder or select_photo.");
        if (!Process.Items.Any()) Process.Refresh();
    }

    private async Task WaitForPhoto()
    {
        var until = DateTime.UtcNow + LoadTimeout;
        while (DateTime.UtcNow < until)
        {
            var ready = await OnUi(() => main.SelectedFile == null
                || Process.HasError
                || (Process.HasPhoto && Process.PhotoName == main.SelectedFile.FileName));
            if (ready) return;
            await Task.Delay(100);
        }
    }
}
