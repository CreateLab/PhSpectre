using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PhSpectre.Avalonia.Services;

namespace PhSpectre.Mcp;

[McpServerToolType]
public sealed class PhSpectreTools(AppAutomation app)
{
    private async Task<T> Guard<T>(Func<Task<T>> work)
    {
        try { return await app.Working(work); }
        catch (InvalidOperationException ex) { throw new McpException(ex.Message); }
    }

    [McpServerTool(Name = "get_guide", ReadOnly = true), Description(
        "How to edit photos well. Topics: basics (read first: choosing, level, crop and rule of thirds, light, colour, restraint), portrait, wildlife, landscape, night, looks. "
        + "The guides are defaults; what the user asks for always wins.")]
    public string GetGuide([Description("basics, portrait, wildlife, landscape, night or looks")] string topic = "basics") =>
        Guides.Read(topic) ?? throw new McpException($"Unknown topic '{topic}'. Known: {string.Join(", ", Guides.Topics)}.");

    [McpServerTool(Name = "get_state", ReadOnly = true), Description("Open folder, photo list, selected photo, active look, undo/redo availability.")]
    public Task<AutomationState> GetState() => Guard(app.GetState);

    [McpServerTool(Name = "open_folder"), Description("Open a folder of JPEG, HEIF, TIFF or RAW photos in the app and select the first one.")]
    public Task<AutomationState> OpenFolder([Description("Absolute folder path")] string path) => Guard(() => app.OpenFolder(path));

    [McpServerTool(Name = "focus_stack"), Description(
        "Focus-stack photos of the open folder (in list order) into one sharp picture saved next to the first frame as <first>_stack.jpg; when done it opens in the app and can be edited and exported. " +
        "Starts a background job and returns at once: poll get_stack_status (hundreds of full-size frames take minutes).")]
    public Task<AutomationStackStatus> FocusStack(
        [Description("1-based first frame of the list, default 1")] int? from = null,
        [Description("1-based last frame of the list, default the last photo")] int? to = null,
        [Description("How strictly the sharpest frame wins at each point, 1..64, default 24; lower blends more frames (softer), higher picks one frame (crisper, can be harsher)")] int? strength = null,
        [Description("Smoothing radius 1..12, default 3")] int? radius = null,
        [Description("Align frames for focus breathing and hand shake, default true")] bool align = true,
        [Description("Pick the frames automatically: measures every frame's sharpness and keeps the continuous run around the sharpest one, dropping the blurred ends. from/to, when given, limit the search")] bool auto = false,
        [Description("With auto: a frame is kept while its sharpness is at least this share of the best frame, 0.05..1, default 0.6")] double? keep = null) =>
        Guard(() => app.StartFocusStack(from, to, strength, radius, align, auto, keep));

    [McpServerTool(Name = "get_stack_status", ReadOnly = true), Description("State of the focus stack job: idle, running, done, failed or cancelled, with progress 0..1 and the result path.")]
    public AutomationStackStatus GetStackStatus() => app.GetStackStatus();

    [McpServerTool(Name = "cancel_focus_stack"), Description("Cancel the running focus stack job.")]
    public AutomationStackStatus CancelFocusStack() => app.CancelFocusStack();

    [McpServerTool(Name = "select_photo"), Description("Select a photo of the open folder by file name or by 1-based index.")]
    public Task<AutomationState> SelectPhoto(
        [Description("File name, e.g. DSCF0001.JPG")] string? name = null,
        [Description("1-based position in the list")] int? index = null) => Guard(() => app.SelectPhoto(name, index));

    [McpServerTool(Name = "rank_photos"), Description(
        "Rank the photos of the open folder by technical quality, best first. Score 0..100 combines sharpness (of the subject or the face when one is found), "
        + "exposure (clipping, brightness, range), noise (from the EXIF ISO, null when missing) and horizon tilt. It is not an aesthetic judgement. "
        + "'index' is the 1-based position in the app's list (use it with select_photo). Takes a few seconds per ten photos the first time.")]
    public Task<IReadOnlyList<AutomationRank>> RankPhotos(
        [Description("Leave the app's photo list sorted by quality (default); false restores the name order")] bool sortList = true,
        [Description("Return only the best N photos")] int? top = null) => Guard(() => app.RankPhotos(sortList, top));

    [McpServerTool(Name = "analyze_photo", ReadOnly = true), Description(
        "Start here. One look at the selected ORIGINAL photo: EXIF, brightness and clipping (percent), colour cast, sharpness 0..100, noise, the straighten value that would level it, "
        + "where a face and the main subject are (0..1 of the uncropped photo), starting light values, a list of likely problems and the get_guide topics that fit. "
        + "All of it is a hint, not an order: the user's request wins. Takes a few seconds.")]
    public Task<AutomationAnalysis> AnalyzePhoto() => Guard(app.Analyze);

    [McpServerTool(Name = "check_photo", ReadOnly = true), Description(
        "Check the edited result with numbers, far cheaper than looking at it: brightness, clipped and near-white highlights, crushed shadows (percent), "
        + "and the face skin (brightness, hue in degrees, about 13..32 is healthy, saturation) with a verdict such as pink/magenta, yellow/green, grey or too dark. "
        + "'problems' lists what to fix. Call it after changing light or colour instead of get_preview.")]
    public Task<AutomationCheck> CheckPhoto() => Guard(app.Check);

    [McpServerTool(Name = "analyze_photos", ReadOnly = true), Description(
        "analyze_photo for up to 10 photos in one call, computed in parallel, without selecting them. Use it at the start of a series instead of one call per photo.")]
    public Task<IReadOnlyList<AutomationPhotoAnalysis>> AnalyzePhotos([Description("1..10 file names of the open folder")] List<string> photos) =>
        Guard(() => app.AnalyzeMany(photos));

    [McpServerTool(Name = "check_photos", ReadOnly = true), Description(
        "check_photo for up to 10 photos in one call, each with its own saved edit, computed in parallel, without selecting them. "
        + "Use it after apply_to_all or at the end of a series to find the photos that still need work. AI denoise is left out of the measurement.")]
    public Task<IReadOnlyList<AutomationPhotoCheck>> CheckPhotos([Description("1..10 file names of the open folder")] List<string> photos) =>
        Guard(() => app.CheckMany(photos));

    [McpServerTool(Name = "match_skin"), Description(
        "Set the exposure of the selected photo so that face skin gets the target brightness (0..100). Use it to give a series shot in the same light equally bright faces, without looking at pictures. "
        + "Moves the exposure at most 1.2 EV, pulling highlights down when needed so that nothing blows out. Fails when there is no face. Apply the look first, then this.")]
    public Task<AutomationSkinMatch> MatchSkin(
        [Description("Default 63, a bright natural face. Lower (45..55) for dark skin, night or low-key shots")] double target = 63)
        => Guard(() => app.MatchSkin(target));

    [McpServerTool(Name = "get_adjustments", ReadOnly = true), Description("Current edit values of the selected photo (only those that are changed) and the allowed crop choices.")]
    public Task<AutomationAdjustments> GetAdjustments() => Guard(app.GetAdjustments);

    [McpServerTool(Name = "set_adjustments"), Description(
        "Change the edit of the selected photo; it updates in the app window. 'values' maps names to numbers: exposure (-5..5 EV), "
        + "straighten (-15..15), zoom (1..4) zooms into the middle, pan_x/pan_y move the crop window over the photo as a fraction of the crop's own size: positive pan_x moves the window right (the content shifts left), positive pan_y moves it down; each axis is clamped to the room the photo leaves, so a 4:5 crop of a landscape photo at zoom 1 has no vertical room and needs zoom above 1 to pan up or down; "
        + "contrast/highlights/shadows/whites/blacks/saturation/vibrance (-100..100), temperature/tint (-200..200), clarity (-100..100, local contrast in the midtones; negative softens), texture (-100..100, fine detail; negative smooths skin and surfaces), dehaze (-100..100, positive cuts haze and adds depth, negative adds a soft veil), vignette (-100..100, negative darkens the edges, positive lightens them), "
        + "sharpness/grain/glow/halation/skin_smoothing/background_blur (0..100), defringe (0..100, removes purple and green colour fringes along high-contrast edges), background_light/background_saturation (-100..100; the background is found by AI). "
        + "Noise: ai_denoise (0..70, values above 70 are limited to 70; it is a neural denoiser that repaints detail when pushed, so use 50..70 on noisy shots such as ISO 1600 and up, 20..40 on mild noise) and noise_luma/noise_color (0..100, classic denoise, a fallback when AI denoise is unavailable). "
        + "Run measure_noise first and denoise BEFORE sharpening or clarity, which amplify noise. get_preview is a small downscaled picture and never shows the AI denoise: judge noise with get_detail_preview. grain adds noise: leave it at 0 on noisy photos. "
        + "Lens: distortion (-100..100) and keystone_v/keystone_h (-100..100, straighten converging verticals or horizontals). "
        + "Colour mixer, curves, colour grading and colour replacement go in their own arguments. Unlisted values stay as they are unless reset is true.")]
    public Task<AutomationAdjustments> SetAdjustments(
        [Description("Adjustment name to value")] Dictionary<string, double>? values = null,
        [Description("Crop ratio: Original, 1:1, 4:5, 5:4, 3:2, 2:3, 16:9, 9:16")] string? crop = null,
        [Description("Rotation in quarter turns clockwise, 0..3. Applied first and resets the pan; pan_x/pan_y in the same call are applied after it")] int? rotateQuarters = null,
        [Description("Zero every adjustment (including mixer, curves and replacement) before applying the rest; crop, rotation, flips and healed spots stay")] bool reset = false,
        [Description("Colour mixer, -100..100: <hue|saturation|luminance>_<red|orange|yellow|green|aqua|blue|purple|magenta>, e.g. {\"hue_orange\": -20, \"saturation_blue\": 30}")] Dictionary<string, double>? hsl = null,
        [Description("Colour replacement, the hue ring: center (0..360 degrees, the colour to pick), width (5..90), softness (0..100), then hue (-180..180), saturation and luminance (-100..100) applied to it")] Dictionary<string, double>? replace = null,
        [Description("Tone curves: master, red, green or blue to a list of [x, y] points in 0..255 (2..16 points, x ascending), e.g. {\"master\": [[0,0],[64,50],[192,210],[255,255]]}. An empty list straightens that curve")] Dictionary<string, List<List<double>>>? curves = null,
        [Description("Colour grading, tints for shadows, midtones and highlights: shadow_hue/mid_hue/high_hue (0..360 degrees) with shadow_amount/mid_amount/high_amount (0..100), and balance (-100..100, moves the shadow/highlight split). E.g. {\"shadow_hue\": 210, \"shadow_amount\": 30, \"high_hue\": 40, \"high_amount\": 20}")] Dictionary<string, double>? grade = null,
        [Description("Mirror the framed picture left to right. Applied after rotation, crop and straighten")] bool? flipHorizontal = null,
        [Description("Mirror the framed picture top to bottom")] bool? flipVertical = null)
        => Guard(() => app.SetAdjustments(values, crop, rotateQuarters, reset, hsl, replace, curves, grade, flipHorizontal, flipVertical));

    [McpServerTool(Name = "auto_straighten"), Description("Level the selected photo: finds the horizon or the dominant vertical lines and sets 'straighten' (within ±15°). Fails when no clear line is found.")]
    public Task<AutomationAdjustments> AutoStraighten() => Guard(app.AutoStraighten);

    private const string MaskValues =
        "Local adjustments inside the mask: exposure (-5..5), contrast/highlights/shadows/whites/blacks/temperature/tint/saturation/vibrance/clarity (-100..100), sharpness (0..100).";

    private const string MaskShape =
        "Shape, in the current framing: x/y are 0..1 across the visible picture from its top-left corner, radii are fractions of the visible picture's short side. "
        + "radial: x, y (centre), radius (or radius_x/radius_y), angle (degrees, relative to the unrotated photo), feather (0..100, 0 is a hard edge). "
        + "linear: x0, y0, x1, y1 (full effect at the first point, none at the second). area: left, top, right, bottom. Keys not listed stay as they are; the shape stays pinned to the photo if you crop later.";

    [McpServerTool(Name = "list_masks", ReadOnly = true), Description(
        "Masks of the selected photo with their local adjustments, shape (radial, linear, area) and coverage_percent, the share of the visible picture the mask selects, "
        + "so you can see what a subject/person/skin mask found. coverage_percent and box are null while an AI mask is still being worked out. "
        + "box is where the mask actually lies in the visible picture (left, top, right, bottom, center_x, center_y, all 0..1): use it to put a radial or linear light on the subject, e.g. a radial mask with shape x=center_x, y=center_y.")]
    public Task<IReadOnlyList<AutomationMask>> ListMasks() => Guard(app.ListMasks);

    [McpServerTool(Name = "add_mask"), Description(
        "Add a mask to the selected photo and set what it adjusts, so only that part of the picture changes. "
        + "kind: subject (the main subject, AI), person, skin (face and body), face (face skin only), hair, clothes, area, radial, linear. "
        + "area is a rectangle (left, top, right, bottom in shape; starts in the middle) that selects the main subject found INSIDE it: to pick one bird out of a flock or a busy frame, "
        + "add an area mask and move it over that bird, then read its box with list_masks. " + MaskValues)]
    public Task<IReadOnlyList<AutomationMask>> AddMask(
        [Description("subject, person, skin, face, hair, clothes, area, radial or linear")] string kind,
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

    [McpServerTool(Name = "list_looks", ReadOnly = true), Description("Looks available for the selected photo and which one is active: LUT (.cube colour lookups), Preset (Lightroom presets) and Look (the user's saved looks); 'kind' says which, 'category' groups them, 'description' says what a built-in one does. Compare candidates with preview_looks, apply one with apply_look.")]
    public Task<IReadOnlyList<AutomationLook>> ListLooks() => Guard(app.ListLooks);

    [McpServerTool(Name = "preview_looks", ReadOnly = true), Description(
        "See looks on the selected photo before choosing: returns the current edit without a look, then one small picture per look at full strength (masks not shown). "
        + "Nothing is changed. At most 9 per call.")]
    public async Task<IEnumerable<ContentBlock>> PreviewLooks(
        [Description("Ids or names from list_looks")] List<string>? looks = null,
        [Description("Or a whole category, e.g. Film, Cinema, Portrait, B&W")] string? category = null)
    {
        var previews = await Guard(() => app.PreviewLooks(looks, category));
        var blocks = new List<ContentBlock>();
        foreach (var preview in previews)
        {
            blocks.Add(new TextContentBlock { Text = preview.Label });
            if (preview.Jpeg != null) blocks.Add(ImageContentBlock.FromBytes(preview.Jpeg, "image/jpeg"));
        }
        return blocks;
    }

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

    [McpServerTool(Name = "crop_to"), Description(
        "The way to crop: say which rectangle of the UNCROPPED photo should stay, as you see it in get_preview before any crop (0..1 from the top-left corner). "
        + "The app picks the nearest ratio (or uses yours), zooms and pans so the rectangle is inside the frame, and returns what really stayed in 'kept' "
        + "(it can be a bit wider or taller than asked, because of the ratio). Replaces any earlier crop. "
        + "Then look at get_preview and check all four edges; call again with other numbers if something is cut or wasted.")]
    public Task<AutomationCrop> CropTo(double left, double top, double right, double bottom,
        [Description("Optional: Original, 1:1, 4:5, 5:4, 3:2, 2:3, 16:9, 9:16")] string? ratio = null)
        => Guard(() => app.CropTo(left, top, right, bottom, ratio));

    [McpServerTool(Name = "frame_mask"), Description(
        "Crop the selected photo to a mask: zooms and pans (the 'zoom', 'pan_x', 'pan_y' adjustments) so the mask's bounding box fills the frame with a margin around it. "
        + "Use it on a subject mask to cut a small bird or person out of a wide shot. Keeps the aspect crop and rotation; resets any earlier zoom and pan first. "
        + "Zoom is capped at 4x, so a very small subject is framed as tightly as that allows. Set the crop ratio (set_adjustments crop) first. "
        + "Returns where the mask box ended up in the frame (0..1) and 'fits': false with a note when the subject still touches or crosses a frame edge (the original photo ends there). "
        + "centerX/centerY (0..1 across the current crop at zoom 1, i.e. the same picture the mask is drawn on) put the subject somewhere else than the middle, e.g. 0.4 for the bird on the left third.")]
    public Task<AutomationFraming> FrameMask(
        [Description("1-based index or name from list_masks")] string mask,
        [Description("Empty space around the mask box as a share of its size on each side, 0..1, default 0.25")] double margin = 0.25,
        [Description("Optional: the point of the picture to centre the frame on, instead of the mask's middle")] double? centerX = null,
        [Description("Optional: see centerX")] double? centerY = null)
        => Guard(() => app.FrameMask(mask, margin, centerX, centerY));

    [McpServerTool(Name = "measure_noise", ReadOnly = true), Description(
        "Measure the noise of the selected photo at full resolution (not the downscaled preview) and suggest settings. Returns the EXIF ISO, luma and chroma noise (sigma on a 0..255 scale), "
        + "a level (low, moderate, high, very high), whether AI denoise is available and suggested ai_denoise / noise_luma / noise_color values (AI denoise is capped at 70). "
        + "Heavy zoom makes noise more visible, so call it after framing. Takes a second or two.")]
    public Task<AutomationNoise> MeasureNoise() => Guard(app.MeasureNoise);

    [McpServerTool(Name = "get_detail_preview", ReadOnly = true), Description(
        "A 100% crop of the selected photo rendered exactly as export would (full resolution, AI denoise, sharpening, grain, masks, crop), so you can judge noise, grain, halos and sharpness. "
        + "Unlike get_preview it is not downscaled and it includes the AI denoise. Centred on a mask or a region of the edited picture, or on the middle. "
        + "Slow (several seconds, it renders the whole frame): use it a few times per photo, not after every tweak.")]
    public async Task<IEnumerable<ContentBlock>> GetDetailPreview(
        [Description("1-based index or name of a mask from list_masks to centre on")] string? mask = null,
        [Description("Rectangle of the edited picture to show: left, top, right, bottom as 0..1")] Dictionary<string, double>? region = null,
        [Description("Side of the crop in pixels, 256..1600, default 800")] int size = 800)
    {
        var (bytes, mime) = await Guard(() => app.DetailPreview(mask, region, size));
        return [ImageContentBlock.FromBytes(bytes, mime)];
    }

    [McpServerTool(Name = "export"), Description(
        "Export the selected photo with its edit. Returns the path at once and saves in the background, so go straight on to the next photo; "
        + "after the last one call get_export_status(wait=true) and check queue.failed. "
        + "Without a path it goes to the app's save folder (or next to the original) under a new name; the original is never overwritten. "
        + "The size is full resolution unless you ask otherwise; it does not follow the app's social-media preset.")]
    public Task<string> Export(
        [Description("Optional output .jpg or .png path")] string? path = null,
        [Description("original (default, full resolution), half, or a padded canvas: square (1080x1080), instagram (1080x1350), story (1080x1920), landscape (1920x1080)")] string? size = null,
        [Description("JPEG quality 1..100; the app's setting when omitted")] int? quality = null,
        [Description("Return only when the file is written")] bool wait = false)
        => Guard(() => app.Export(path, size, quality, wait));

    [McpServerTool(Name = "apply_to_all"), Description(
        "Copy the edit of the selected photo (adjustments, look, frame, masks) to other photos of the folder in one call, with per-photo corrections. "
        + "Each photo keeps its own crop, rotation, zoom, pan and lens corrections unless perPhoto changes them; AI masks are found anew on every photo. "
        + "It replaces the earlier edit of those photos and cannot be undone for them (only the selected photo has undo). "
        + "Put all per-photo corrections in the same call: calling it again copies the selected photo's edit over them. Then use batch_export.")]
    public Task<AutomationApplied> ApplyToAll(
        [Description("File names to apply to; all photos in the list when omitted")] List<string>? photos = null,
        [Description("File name to its own corrections, applied on top of the copied edit: values uses the names of set_adjustments, crop its ratios, e.g. {\"DSCF0002.JPG\": {\"values\": {\"exposure\": 0.4, \"ai_denoise\": 50}, \"crop\": \"4:5\"}}")] Dictionary<string, AutomationOverride>? perPhoto = null)
        => Guard(() => app.ApplyToAll(photos, perPhoto));

    [McpServerTool(Name = "batch_export"), Description(
        "Export many photos, each with its own saved edit; a photo that was never edited gets the look of the selected one. Originals and existing files are never overwritten (<name>_graded.jpg). "
        + "Starts a background job and returns at once: poll get_export_status (full-size photos with AI denoise take a while each).")]
    public Task<AutomationExportStatus> BatchExport(
        [Description("File names to export; all photos in the list when omitted")] List<string>? photos = null,
        [Description("Output folder; the app's save folder (or next to the originals) when omitted")] string? folder = null,
        [Description("original (default, full resolution), half, or a padded canvas: square (1080x1080), instagram (1080x1350), story (1080x1920), landscape (1920x1080)")] string? size = null,
        [Description("JPEG quality 1..100; the app's setting when omitted")] int? quality = null)
        => Guard(() => app.StartBatchExport(photos, folder, size, quality));

    [McpServerTool(Name = "get_export_status", ReadOnly = true), Description(
        "State of the batch export job (idle, running, done, failed or cancelled, with progress 0..1, the saved paths and the photos that failed), "
        + "and in 'queue' the photos of export: how many are still waiting, how many are saved and which failed.")]
    public Task<AutomationExportStatus> GetExportStatus(
        [Description("Wait (up to 90 s) until every queued export is written")] bool wait = false) => Guard(() => app.GetExportStatus(wait));

    [McpServerTool(Name = "cancel_export"), Description("Cancel the running batch export; photos already saved stay.")]
    public Task<AutomationExportStatus> CancelExport() => Guard(app.CancelExport);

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
        + "ask for more px or png when you need detail. Pass a mask to see what it selects, tinted red over the picture. "
        + "compare=true puts the original (same crop, left) next to the edit (right); grid=true draws the rule-of-thirds lines.")]
    public async Task<IEnumerable<ContentBlock>> GetPreview(
        [Description("Longest side in pixels, 128..1600, default 1024")] int maxSide = AppAutomation.DefaultPreviewSide,
        [Description("jpeg (default) or png")] string format = "jpeg",
        [Description("1-based index or name of a mask from list_masks to draw over the picture")] string? mask = null,
        [Description("Before and after side by side")] bool compare = false,
        [Description("Draw rule-of-thirds lines")] bool grid = false)
    {
        bool jpeg = !string.Equals(format, "png", StringComparison.OrdinalIgnoreCase);
        var (bytes, mime) = await Guard(() => app.Preview(maxSide, jpeg, mask, compare, grid));
        return [ImageContentBlock.FromBytes(bytes, mime)];
    }
}
