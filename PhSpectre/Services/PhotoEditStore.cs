using System.Globalization;
using System.Text.Json;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;

namespace PhSpectre.Services;

// Everything the user has set for one photo: the look layers, the border and the adjustments.
public sealed record PhotoEdit(string? PresetId, double PresetStrength, bool PresetOn,
    string? LutId, double LutStrength, bool LutOn, PhotoFrame? Frame, bool FrameOn, PhotoAdjust Adjust,
    string? SavedId = null, double SavedStrength = 100, bool SavedOn = true)
{
    // Copied settings go to other photos without the crop, which belongs to the picture it was made on.
    public PhotoEdit WithGeometryOf(PhotoAdjust? other)
    {
        var own = other ?? new PhotoAdjust();
        return this with
        {
            Adjust = Adjust with
            {
                Quarter = own.Quarter, Straighten = own.Straighten, Zoom = own.Zoom, Aspect = own.Aspect,
                PanX = own.PanX, PanY = own.PanY,
            }
        };
    }
}

// The edits of photos, kept between sessions in one JSON file.
public sealed class PhotoEditStore
{
    public const int MaxPhotos = 2000;

    private sealed record Item(PhotoEdit Edit, DateTime SavedUtc);

    private readonly string _path;
    private readonly object _gate = new();
    private Dictionary<string, Item> _items = [];

    public PhotoEditStore(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                _items = JsonSerializer.Deserialize<Dictionary<string, Item>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            SafeFiles.KeepUnreadable(path);
        }
        foreach (var key in _items.Where(i => i.Value?.Edit?.Adjust == null).Select(i => i.Key).ToList()) _items.Remove(key);
    }

    // The same photo under another path (a new temporary copy on a phone) gets the same key: name, size and the time
    // it was taken.
    public static string KeyFor(string path, string fileName)
    {
        long size = 0;
        string taken = "";
        try
        {
            size = new FileInfo(path).Length;
            var exif = HeifContainerReader.IsHeifFile(path)
                ? HeifContainerReader.TryReadExifProfile(path)
                : Image.Identify(path)?.Metadata.ExifProfile;
            if (exif != null && exif.TryGetValue(ExifTag.DateTimeOriginal, out var value)) taken = value.Value ?? "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ImageFormatException)
        {
            // The name alone still tells photos apart within a folder.
        }
        return string.Join("|", fileName, size.ToString(CultureInfo.InvariantCulture), taken);
    }

    public PhotoEdit? Get(string key)
    {
        lock (_gate) return _items.TryGetValue(key, out var item) ? item.Edit : null;
    }

    public void Set(string key, PhotoEdit edit) => SetMany([(key, edit)]);

    public void SetMany(IEnumerable<(string Key, PhotoEdit Edit)> edits)
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            foreach (var (key, edit) in edits) _items[key] = new Item(edit, now);
            // The photos edited longest ago go first.
            if (_items.Count > MaxPhotos)
                foreach (var key in _items.OrderBy(i => i.Value.SavedUtc).Take(_items.Count - MaxPhotos).Select(i => i.Key).ToList())
                    _items.Remove(key);
            Save();
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_items));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Editing goes on; the next change tries again.
        }
    }
}
