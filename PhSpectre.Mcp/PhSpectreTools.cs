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
        + "straighten (-15..15), zoom (1..4) zooms into the middle, pan_x/pan_y move the crop window over the photo as a fraction of the crop's own size: positive pan_x moves the window right (the content shifts left), positive pan_y moves it down; each axis is clamped to the room the photo leaves, so a 4:5 crop of a landscape photo at zoom 1 has no vertical room and needs zoom above 1 to pan up or down; "
        + "contrast/highlights/shadows/whites/blacks/saturation/vibrance/temperature/tint (-100..100), clarity (-100..100, local contrast in the midtones; negative softens), vignette (-100..100, negative darkens the edges, positive lightens them), "
        + "sharpness/grain/glow/halation/noise_luma/noise_color/ai_denoise/skin_smoothing/background_blur (0..100), background_light/background_saturation (-100..100; the background is found by AI). "
        + "Colour mixer, curves and colour replacement go in their own arguments. Unlisted values stay as they are unless reset is true.")]
    public Task<AutomationAdjustments> SetAdjustments(
        [Description("Adjustment name to value")] Dictionary<string, double>? values = null,
        [Description("Crop ratio: Original, 1:1, 4:5, 5:4, 3:2, 2:3, 16:9, 9:16")] string? crop = null,
        [Description("Rotation in quarter turns clockwise, 0..3. Applied first and resets the pan; pan_x/pan_y in the same call are applied after it")] int? rotateQuarters = null,
        [Description("Zero every adjustment (including mixer, curves and replacement) before applying the rest")] bool reset = false,
        [Description("Colour mixer, -100..100: <hue|saturation|luminance>_<red|orange|yellow|green|aqua|blue|purple|magenta>, e.g. {\"hue_orange\": -20, \"saturation_blue\": 30}")] Dictionary<string, double>? hsl = null,
        [Description("Colour replacement, the hue ring: center (0..360 degrees, the colour to pick), width (5..90), softness (0..100), then hue (-180..180), saturation and luminance (-100..100) applied to it")] Dictionary<string, double>? replace = null,
        [Description("Tone curves: master, red, green or blue to a list of [x, y] points in 0..255 (2..16 points, x ascending), e.g. {\"master\": [[0,0],[64,50],[192,210],[255,255]]}. An empty list straightens that curve")] Dictionary<string, List<List<double>>>? curves = null)
        => Guard(() => app.SetAdjustments(values, crop, rotateQuarters, reset, hsl, replace, curves));

    [McpServerTool(Name = "auto_straighten"), Description("Level the selected photo: finds the horizon or the dominant vertical lines and sets 'straighten' (within ±15°). Fails when no clear line is found.")]
    public Task<AutomationAdjustments> AutoStraighten() => Guard(app.AutoStraighten);

    private const string MaskValues =
        "Local adjustments inside the mask: exposure (-3..3), contrast/highlights/shadows/whites/blacks/temperature/tint/saturation/vibrance/clarity (-100..100), sharpness (0..100).";

    private const string MaskShape =
        "Shape, in the current framing: x/y are 0..1 across the visible picture from its top-left corner, radii are fractions of the visible picture's short side. "
        + "radial: x, y (centre), radius (or radius_x/radius_y), angle (degrees, relative to the unrotated photo), feather (0..100, 0 is a hard edge). "
        + "linear: x0, y0, x1, y1 (full effect at the first point, none at the second). area: left, top, right, bottom. Keys not listed stay as they are; the shape stays pinned to the photo if you crop later.";

    [McpServerTool(Name = "list_masks", ReadOnly = true), Description(
        "Masks of the selected photo with their local adjustments, shape (radial, linear, area) and coverage_percent, the share of the visible picture the mask selects, "
        + "so you can see what a subject/person/skin mask found. coverage_percent is null while an AI mask is still being worked out.")]
    public Task<IReadOnlyList<AutomationMask>> ListMasks() => Guard(app.ListMasks);

    [McpServerTool(Name = "add_mask"), Description(
        "Add a mask to the selected photo and set what it adjusts, so only that part of the picture changes. "
        + "kind: subject (the main subject, AI), person, skin, area (rectangle in the middle), radial, linear. " + MaskValues)]
    public Task<IReadOnlyList<AutomationMask>> AddMask(
        [Description("subject, person, skin, area, radial or linear")] string kind,
        [Description("Local adjustment name to value")] Dictionary<string, double>? values = null,
        [Description("Mask strength 0..100, default 100")] double? amount = null,
        [Description("Adjust everything except the masked part")] bool invert = false,
        [Description(MaskShape)] Dictionary<string, double>? shape = null,
        [Description("Edge softness 0..100: blurs the mask edge so a strong change leaves no outline. New subject, person and skin masks start at 15")] double? softness = null)
        => Guard(() => app.AddMask(kind, values, amount, invert, shape, softness));

    [McpServerTool(Name = "set_mask"), Description("Change a mask by 1-based index or name, including moving and resizing a radial, linear or area mask. Values not listed stay as they are. " + MaskValues)]
    public Task<IReadOnlyList<AutomationMask>> SetMask(
        [Description("1-based index or name from list_masks")] string mask,
        Dictionary<string, double>? values = null,
        [Description("Mask strength 0..100")] double? amount = null,
        bool? enabled = null,
        bool? invert = null,
        [Description(MaskShape)] Dictionary<string, double>? shape = null,
        [Description("Edge softness 0..100: blurs the mask edge so a strong change leaves no outline. New subject, person and skin masks start at 15")] double? softness = null)
        => Guard(() => app.SetMask(mask, values, amount, enabled, invert, shape, softness));

    [McpServerTool(Name = "remove_mask"), Description("Delete a mask by 1-based index or name.")]
    public Task<IReadOnlyList<AutomationMask>> RemoveMask([Description("1-based index or name from list_masks")] string mask)
        => Guard(() => app.RemoveMask(mask));

    [McpServerTool(Name = "list_looks", ReadOnly = true), Description("Looks available for the selected photo and which one is active: LUT (.cube colour lookups), Preset (Lightroom presets) and Look (the user's saved looks); 'kind' says which, 'category' groups them. Apply one with apply_look.")]
    public Task<IReadOnlyList<AutomationLook>> ListLooks() => Guard(app.ListLooks);

    [McpServerTool(Name = "apply_look"), Description("Apply a LUT, preset or saved look from list_looks by id or exact name, optionally with a strength of 0..100. Applying a look replaces the active one of the same kind.")]
    public Task<AutomationState> ApplyLook(string look, [Description("0..100")] double? strength = null) => Guard(() => app.ApplyLook(look, strength));

    [McpServerTool(Name = "clear_look"), Description("Remove the active look.")]
    public Task<AutomationState> ClearLook() => Guard(app.ClearLook);

    [McpServerTool(Name = "undo"), Description("Undo the last edit of the selected photo.")]
    public Task<AutomationState> Undo() => Guard(app.Undo);

    [McpServerTool(Name = "reset_all"), Description("Return the selected photo to the original: no adjustments, crop, look, frame or masks. It is one step, so undo brings the edit back.")]
    public Task<AutomationState> ResetAll() => Guard(app.ResetAll);

    [McpServerTool(Name = "redo"), Description("Redo the last undone edit.")]
    public Task<AutomationState> Redo() => Guard(app.Redo);

    [McpServerTool(Name = "export"), Description("Export the selected photo with its edit. Without a path it goes to the app's save folder (or next to the original) under a new name; the original is never overwritten.")]
    public Task<string> Export([Description("Optional output .jpg or .png path")] string? path = null) => Guard(() => app.Export(path));

    [McpServerTool(Name = "get_histogram", ReadOnly = true), Description(
        "Cheap numeric look at the selected photo as shown (a few hundred tokens, use it instead of get_preview to judge brightness and contrast). "
        + "Brightness values are 0..100: mean, percentiles p1..p99, 16 brightness bins in percent of pixels (dark to light), clipping percent, mean R/G/B. "
        + "Pass a mask or a region to measure only that part of the edited result, e.g. clipping inside a subject mask.")]
    public Task<AutomationHistogram> GetHistogram(
        [Description("Measure the untouched original instead of the edit")] bool original = false,
        [Description("1-based index or name of a mask from list_masks: only pixels it selects are measured")] string? mask = null,
        [Description("Rectangle of the visible picture to measure: left, top, right, bottom as 0..1 (missing keys mean the edge)")] Dictionary<string, double>? region = null)
        => Guard(() => app.Histogram(original, mask, region));

    [McpServerTool(Name = "get_preview", ReadOnly = true), Description(
        "The selected photo as currently shown in the app, with the edit applied. Defaults to a JPEG of at most 1024 px on the long side, which is cheap to look at; "
        + "ask for more px or png when you need detail. Pass a mask to see what it selects, tinted red over the picture.")]
    public async Task<IEnumerable<ContentBlock>> GetPreview(
        [Description("Longest side in pixels, 128..1600, default 1024")] int maxSide = AppAutomation.DefaultPreviewSide,
        [Description("jpeg (default) or png")] string format = "jpeg",
        [Description("1-based index or name of a mask from list_masks to draw over the picture")] string? mask = null)
    {
        bool jpeg = !string.Equals(format, "png", StringComparison.OrdinalIgnoreCase);
        var (bytes, mime) = await Guard(() => app.Preview(maxSide, jpeg, mask));
        return [ImageContentBlock.FromBytes(bytes, mime)];
    }
}
