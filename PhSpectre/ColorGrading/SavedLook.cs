using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PhSpectre.Rendering;

namespace PhSpectre.ColorGrading;

// A look of the user's own: the sliders without crop and background, a preset and a LUT, in one ".phlook" file (a zip with
// look.json, preset.xmp and lut.cube). It reproduces the picture it was saved from exactly.
public sealed class SavedLook
{
    public const string Extension = ".phlook";
    private const string Manifest = "look.json", PresetFile = "preset.xmp", LutFile = "lut.cube";

    private sealed record Description(string Name, PhotoAdjust? Adjust, float PresetStrength, float LutStrength);

    public required string Name { get; init; }
    public PhotoAdjust Adjust { get; init; } = new();
    public LrPreset? Preset { get; init; }
    public float PresetStrength { get; init; } = 1f;
    public CubeLut? Lut { get; init; }
    public float LutStrength { get; init; } = 1f;

    // The parts of the sliders a look carries: everything but what belongs to one photo, its crop and background.
    public static PhotoAdjust LookPart(PhotoAdjust adjust) =>
        adjust with
        {
            Quarter = 0, Straighten = 0, Zoom = 1, Aspect = null, PanX = 0, PanY = 0,
            BackgroundBlur = 0, BackgroundLight = 0, BackgroundSaturation = 0
        };

    public static byte[] Pack(string name, PhotoAdjust adjust, byte[]? preset, float presetStrength, byte[]? lut, float lutStrength)
    {
        ArgumentNullException.ThrowIfNull(adjust);
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string entry, byte[] data)
            {
                using var stream = zip.CreateEntry(entry).Open();
                stream.Write(data);
            }
            var description = new Description(name, LookPart(adjust.Normalized()), presetStrength, lutStrength);
            Add(Manifest, JsonSerializer.SerializeToUtf8Bytes(description));
            if (preset != null) Add(PresetFile, preset);
            if (lut != null) Add(LutFile, lut);
        }
        return memory.ToArray();
    }

    // Throws FormatException for anything that is not a look.
    public static SavedLook Parse(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        try
        {
            using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
            byte[]? Read(string entry)
            {
                if (zip.GetEntry(entry) is not { } found) return null;
                using var stream = found.Open();
                using var data = new MemoryStream();
                var buffer = new byte[81920];
                int n;
                // The size written in the archive is not trusted.
                while ((n = stream.Read(buffer)) > 0)
                {
                    if (data.Length + n > GradeLibrary.MaxFileBytes) throw new FormatException("A part of the look is too large.");
                    data.Write(buffer, 0, n);
                }
                return data.ToArray();
            }
            var utf8 = new UTF8Encoding(false, true);
            var json = Read(Manifest) ?? throw new FormatException("Not a PhSpectre look.");
            var description = JsonSerializer.Deserialize<Description>(json) ?? throw new FormatException("Not a PhSpectre look.");
            var preset = Read(PresetFile);
            var lut = Read(LutFile);
            return new SavedLook
            {
                Name = description.Name?.Trim() ?? "",
                Adjust = LookPart((description.Adjust ?? new PhotoAdjust()).Normalized()),
                Preset = preset == null ? null : LrPreset.Parse(utf8.GetString(preset)),
                PresetStrength = Share(description.PresetStrength),
                Lut = lut == null ? null : CubeLut.Parse(utf8.GetString(lut)),
                LutStrength = Share(description.LutStrength),
            };
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or DecoderFallbackException or NotSupportedException)
        {
            throw new FormatException("Not a PhSpectre look.", e);
        }
    }

    private static float Share(float v) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;
}
