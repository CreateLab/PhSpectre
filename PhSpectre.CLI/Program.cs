using System.Text.Json;
using PhSpectre;
using PhSpectre.Heif;
using PhSpectre.Recipes;
using PhSpectre.Rendering;
using PhSpectre.Services.Raw;

RawSupport.Register();
HeifDesktopSupport.Register();

if (args.Length > 0 && args[0] == "lut")
{
    if (args.Length < 3)
    {
        Console.Error.WriteLine("Usage: phspectre lut <in.jpg> <look.cube> [out.jpg] [--strength 0..1]");
        return 1;
    }

    string inPath = args[1], cubePath = args[2], outPath = "";
    float strength = 1f;
    for (int i = 3; i < args.Length; i++)
    {
        if (args[i] == "--strength" && i + 1 < args.Length
            && float.TryParse(args[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out strength))
            i++;
        else if (!args[i].StartsWith("--") && outPath == "") outPath = args[i];
        else { Console.Error.WriteLine($"Unknown argument: {args[i]}"); return 1; }
    }
    if (outPath == "")
        outPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(inPath))!,
            Path.GetFileNameWithoutExtension(inPath) + "_" + Path.GetFileNameWithoutExtension(cubePath) + ".jpg");

    try
    {
        bool isXmp = Path.GetExtension(cubePath).Equals(".xmp", StringComparison.OrdinalIgnoreCase);
        PhSpectre.ColorGrading.CubeLut? lut = null;
        PhSpectre.ColorGrading.LrPreset? preset = null;
        if (isXmp)
        {
            preset = PhSpectre.ColorGrading.LrPreset.Load(cubePath);
            Console.WriteLine($"Preset: {preset.Name}{(preset.Skipped.Count > 0 ? " (not supported: " + string.Join(", ", preset.Skipped) + ")" : "")}");
        }
        else
        {
            lut = PhSpectre.ColorGrading.CubeLut.Load(cubePath);
            Console.WriteLine($"LUT: {(lut.Is3D ? "3D" : "1D")} size {lut.Size}");
        }

        using var img = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgb24>(inPath);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (preset != null && preset.Get("SkinSmoothing") > 0)
            Console.WriteLine("Skin smoothing is not applied: the command line has no skin model.");
        if (preset != null) PhSpectre.ColorGrading.LrPresetApplier.Apply(img, preset, strength);
        else PhSpectre.ColorGrading.LutApplier.Apply(img, lut!, strength);
        Console.WriteLine($"Graded {img.Width}x{img.Height} in {sw.ElapsedMilliseconds} ms");
        SixLabors.ImageSharp.ImageExtensions.SaveAsJpeg(img, outPath, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = 95 });
        Console.WriteLine($"Saved: {outPath}");
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"LUT failed: {ex.Message}");
        return 1;
    }
}

if (args.Length == 0)
{
    Console.Error.WriteLine("Usage: phspectre <image.jpg> [--colors <n>] [--no-hex] [--hex-below]");
    Console.Error.WriteLine("       [--mode vivid|standard|contrast]");
    Console.Error.WriteLine("       [--no-meta] [--meta-short] [--meta-detail] [--meta-full] [--meta-overlay]");
    Console.Error.WriteLine("       [--theme dark|light] [--bg-blur]");
    Console.Error.WriteLine("       [--sort none|hue|luminance|percent] [--shape rect|rounded|circle] [--show-percent]");
    Console.Error.WriteLine("       [--guide none|thirds|golden|diagonal|cross]");
    Console.Error.WriteLine("       [--recipe [--json]]");
    return 1;
}

string imagePath = args[0];
int? colorCount = null;
bool showHex      = true;
bool hexBelow     = false;
var samplingMode  = SamplingMode.Vivid;
var metaVerbosity = MetaVerbosity.Default;
var metaStyle     = MetaStyle.FilmStrip;
var theme         = Theme.Dark;
var sortOrder     = SortOrder.None;
var swatchShape   = SwatchShape.Rectangle;
bool showPercent  = false;
var compositionGuide = CompositionGuide.None;
bool showRecipe   = false;
bool jsonOutput   = false;
bool bgBlur       = false;

for (int i = 1; i < args.Length; i++)
{
    if (args[i] == "--colors" && i + 1 < args.Length)
    {
        if (!int.TryParse(args[i + 1], out int n) || n < 1 || n > 32)
        {
            Console.Error.WriteLine("--colors must be an integer between 1 and 32.");
            return 1;
        }
        colorCount = n;
        i++;
    }
    else if (args[i] == "--no-hex")      { showHex = false; }
    else if (args[i] == "--hex-below")   { hexBelow = true; }
    else if (args[i] == "--mode" && i + 1 < args.Length)
    {
        samplingMode = args[i + 1].ToLowerInvariant() switch
        {
            "standard" => SamplingMode.Standard,
            "contrast" => SamplingMode.Contrast,
            "vivid"    => SamplingMode.Vivid,
            _ => throw new Exception($"Unknown mode '{args[i + 1]}'. Use vivid, standard or contrast.")
        };
        i++;
    }
    else if (args[i] == "--no-meta")     { metaVerbosity = MetaVerbosity.Off; }
    else if (args[i] == "--meta-short")  { metaVerbosity = MetaVerbosity.Short; }
    else if (args[i] == "--meta-detail") { metaVerbosity = MetaVerbosity.Detail; }
    else if (args[i] == "--meta-full")   { metaVerbosity = MetaVerbosity.Full; }
    else if (args[i] == "--meta-overlay"){ metaStyle = MetaStyle.Overlay; }
    else if (args[i] == "--theme" && i + 1 < args.Length)
    {
        if (args[i + 1].ToLowerInvariant() == "light")       theme = Theme.Light;
        else if (args[i + 1].ToLowerInvariant() == "dark")   theme = Theme.Dark;
        else { Console.Error.WriteLine($"Unknown theme '{args[i + 1]}'. Use 'dark' or 'light'."); return 1; }
        i++;
    }
    else if (args[i] == "--bg-blur")     { bgBlur = true; }
    else if (args[i] == "--sort" && i + 1 < args.Length)
    {
        sortOrder = args[i + 1].ToLowerInvariant() switch
        {
            "none"      => SortOrder.None,
            "hue"       => SortOrder.Hue,
            "luminance" => SortOrder.Luminance,
            "percent"   => SortOrder.Percent,
            _ => throw new Exception($"Unknown sort '{args[i + 1]}'. Use none, hue, luminance or percent.")
        };
        i++;
    }
    else if (args[i] == "--shape" && i + 1 < args.Length)
    {
        swatchShape = args[i + 1].ToLowerInvariant() switch
        {
            "rect"    => SwatchShape.Rectangle,
            "rounded" => SwatchShape.Rounded,
            "circle"  => SwatchShape.Circle,
            _ => throw new Exception($"Unknown shape '{args[i + 1]}'. Use rect, rounded or circle.")
        };
        i++;
    }
    else if (args[i] == "--show-percent") { showPercent = true; }
    else if (args[i] == "--recipe")       { showRecipe = true; }
    else if (args[i] == "--json")         { jsonOutput = true; }
    else if (args[i] == "--guide" && i + 1 < args.Length)
    {
        compositionGuide = args[i + 1].ToLowerInvariant() switch
        {
            "none"     => CompositionGuide.None,
            "thirds"   => CompositionGuide.RuleOfThirds,
            "golden"   => CompositionGuide.GoldenRatio,
            "diagonal" => CompositionGuide.Diagonal,
            "cross"    => CompositionGuide.CenterCross,
            _ => throw new Exception($"Unknown guide '{args[i + 1]}'. Use none, thirds, golden, diagonal or cross.")
        };
        i++;
    }
    else
    {
        Console.Error.WriteLine($"Unknown argument: {args[i]}");
        return 1;
    }
}

if (!File.Exists(imagePath))
{
    Console.Error.WriteLine($"File not found: {imagePath}");
    return 1;
}

string ext = Path.GetExtension(imagePath).ToLowerInvariant();
if (ext is not (".jpg" or ".jpeg" or ".heif" or ".heic" or ".hif" or ".tif" or ".tiff") && !RawImageFormat.IsRawPath(imagePath))
{
    Console.Error.WriteLine("Only JPEG, HEIF/HEIC, TIFF and camera RAW files are supported.");
    return 1;
}

PhSpectre.Models.ColorPalette palette;
try
{
    await using var stream = File.OpenRead(imagePath);
    var extractor = new PaletteExtractor();
    palette = await extractor.ExtractAsync(stream, colorCount, samplingMode);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Failed to extract palette: {ex.Message}");
    return 1;
}

string outputPath = Path.Combine(
    Path.GetDirectoryName(Path.GetFullPath(imagePath))!,
    Path.GetFileNameWithoutExtension(imagePath) + "_palette.png");

PaletteImageRenderer.Render(imagePath, palette, outputPath, showHex, metaVerbosity, metaStyle, theme, hexBelow,
    sortOrder: sortOrder, swatchShape: swatchShape, showPercent: showPercent, compositionGuide: compositionGuide,
    useBlurredBackground: bgBlur);

Console.WriteLine($"Saved: {outputPath}");
foreach (var swatch in palette.Swatches)
    Console.WriteLine($"  {swatch.Hex}  {swatch.Percentage:P1}");

if (showRecipe)
{
    var recipe = RecipeReader.Read(imagePath);
    if (jsonOutput)
    {
        Console.WriteLine(JsonSerializer.Serialize(recipe, new JsonSerializerOptions { WriteIndented = true }));
    }
    else if (recipe == null)
    {
        Console.WriteLine("Recipe: no recipe data (not a recognized Fuji photo, or no MakerNote found).");
    }
    else
    {
        Console.WriteLine();
        Console.WriteLine($"Recipe: {recipe.CameraMake} {recipe.CameraModel}");
        Console.WriteLine($"  Source          : {recipe.Source}{(recipe.RecipeName is { } n ? $" ({n})" : "")}");
        Console.WriteLine($"  Film Simulation : {recipe.FilmSimulation ?? "-"}");
        Console.WriteLine($"  White Balance   : {recipe.WhiteBalance ?? "-"}");
        if (recipe.WhiteBalanceShift is { } shift)
            Console.WriteLine($"  WB Shift        : R{shift.Red:+0;-0;0} B{shift.Blue:+0;-0;0}");
        Console.WriteLine($"  Dynamic Range   : {recipe.DynamicRange ?? "-"}");
        Console.WriteLine($"  Highlight       : {recipe.HighlightTone?.ToString("+0.#;-0.#;0") ?? "-"}");
        Console.WriteLine($"  Shadow          : {recipe.ShadowTone?.ToString("+0.#;-0.#;0") ?? "-"}");
        Console.WriteLine($"  Color           : {recipe.Color?.ToString() ?? "-"}");
        Console.WriteLine($"  Sharpness       : {recipe.Sharpness?.ToString("+0;-0;0") ?? "-"}");
        Console.WriteLine($"  Noise Reduction : {recipe.NoiseReduction?.ToString("+0;-0;0") ?? "-"}");
        Console.WriteLine($"  Clarity         : {recipe.Clarity?.ToString("+0.#;-0.#;0") ?? "-"}");
        Console.WriteLine($"  Grain Effect    : {recipe.GrainEffect ?? "-"}");
        Console.WriteLine($"  Color Chrome    : {recipe.ColorChromeEffect ?? "-"}");
        Console.WriteLine($"  Color Chrome Blue: {recipe.ColorChromeFxBlue ?? "-"}");
        Console.WriteLine($"  B&W Adjustment  : {recipe.BwAdjustment?.ToString("+0;-0;0") ?? "-"}");
    }
}

return 0;
