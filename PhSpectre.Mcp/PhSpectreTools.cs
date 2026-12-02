using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PhSpectre.Avalonia.Services;

namespace PhSpectre.Mcp;

[McpServerToolType]
public sealed class PhSpectreTools(AppAutomation app)
{
    private static async Task<T> Guard<T>(Func<Task<T>> work)
    {
        try { return await work(); }
        catch (InvalidOperationException ex) { throw new McpException(ex.Message); }
    }

    [McpServerTool(Name = "get_state", ReadOnly = true), Description("Open folder, photo list, selected photo, active look, undo/redo availability.")]
    public Task<AutomationState> GetState() => Guard(app.GetState);

    [McpServerTool(Name = "open_folder"), Description("Open a folder of JPEG/HEIF photos in the app and select the first one.")]
    public Task<AutomationState> OpenFolder([Description("Absolute folder path")] string path) => Guard(() => app.OpenFolder(path));

    [McpServerTool(Name = "select_photo"), Description("Select a photo of the open folder by file name or by 1-based index.")]
    public Task<AutomationState> SelectPhoto(
        [Description("File name, e.g. DSCF0001.JPG")] string? name = null,
        [Description("1-based position in the list")] int? index = null) => Guard(() => app.SelectPhoto(name, index));

    [McpServerTool(Name = "get_adjustments", ReadOnly = true), Description("Current edit values of the selected photo and the allowed crop choices.")]
    public Task<AutomationAdjustments> GetAdjustments() => Guard(app.GetAdjustments);

    [McpServerTool(Name = "set_adjustments"), Description(
        "Change the edit of the selected photo; it updates in the app window. 'values' maps names to numbers: exposure (-3..3 EV), "
        + "straighten (-15..15), zoom (1..4), contrast/highlights/shadows/whites/blacks/saturation/vibrance/temperature/tint/vignette (-100..100), "
        + "sharpness/grain/glow/halation/noise_luma/noise_color (0..100). Unlisted values stay as they are unless reset is true.")]
    public Task<AutomationAdjustments> SetAdjustments(
        [Description("Adjustment name to value")] Dictionary<string, double>? values = null,
        [Description("Crop ratio: Original, 1:1, 4:5, 5:4, 3:2, 2:3, 16:9, 9:16")] string? crop = null,
        [Description("Rotation in quarter turns clockwise, 0..3")] int? rotateQuarters = null,
        [Description("Zero every adjustment before applying 'values'")] bool reset = false)
        => Guard(() => app.SetAdjustments(values, crop, rotateQuarters, reset));

    [McpServerTool(Name = "list_looks", ReadOnly = true), Description("Looks available for the selected photo (presets, LUTs, saved looks) and which one is active.")]
    public Task<IReadOnlyList<AutomationLook>> ListLooks() => Guard(app.ListLooks);

    [McpServerTool(Name = "apply_look"), Description("Apply a look by id or exact name, optionally with a strength of 0..100.")]
    public Task<AutomationState> ApplyLook(string look, [Description("0..100")] double? strength = null) => Guard(() => app.ApplyLook(look, strength));

    [McpServerTool(Name = "clear_look"), Description("Remove the active look.")]
    public Task<AutomationState> ClearLook() => Guard(app.ClearLook);

    [McpServerTool(Name = "undo"), Description("Undo the last edit of the selected photo.")]
    public Task<AutomationState> Undo() => Guard(app.Undo);

    [McpServerTool(Name = "redo"), Description("Redo the last undone edit.")]
    public Task<AutomationState> Redo() => Guard(app.Redo);

    [McpServerTool(Name = "export"), Description("Export the selected photo with its edit. Without a path it goes to the app's save folder (or next to the original) under a new name; the original is never overwritten.")]
    public Task<string> Export([Description("Optional output .jpg or .png path")] string? path = null) => Guard(() => app.Export(path));

    [McpServerTool(Name = "get_preview", ReadOnly = true), Description("The selected photo as currently shown in the app, with the edit applied (PNG).")]
    public async Task<IEnumerable<ContentBlock>> GetPreview()
    {
        var png = await Guard(app.Preview);
        return [ImageContentBlock.FromBytes(png, "image/png")];
    }
}
