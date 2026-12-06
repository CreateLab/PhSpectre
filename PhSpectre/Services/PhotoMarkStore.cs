using System.Text.Json;

namespace PhSpectre.Services;

public readonly record struct PhotoMark(int Rating, int Flag)
{
    public const int MaxRating = 5;
    public bool IsEmpty => Rating == 0 && Flag == 0;
}

public sealed class PhotoMarkStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private readonly Dictionary<string, PhotoMark> _items;

    public PhotoMarkStore(string path)
    {
        _path = path;
        _items = new Dictionary<string, PhotoMark>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        try
        {
            if (File.Exists(path))
                foreach (var (key, mark) in JsonSerializer.Deserialize<Dictionary<string, PhotoMark>>(File.ReadAllText(path)) ?? [])
                    if (Clean(mark) is { IsEmpty: false } clean) _items[key] = clean;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            SafeFiles.KeepUnreadable(path);
        }
    }

    public PhotoMark Get(string photoPath)
    {
        lock (_gate) return _items.TryGetValue(photoPath, out var mark) ? mark : default;
    }

    public void Set(string photoPath, PhotoMark mark)
    {
        mark = Clean(mark);
        lock (_gate)
        {
            if (mark.IsEmpty) { if (!_items.Remove(photoPath)) return; }
            else if (_items.TryGetValue(photoPath, out var old) && old == mark) return;
            else _items[photoPath] = mark;
            Save();
        }
    }

    private static PhotoMark Clean(PhotoMark m) => new(Math.Clamp(m.Rating, 0, PhotoMark.MaxRating), Math.Clamp(m.Flag, 0, 2));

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
        }
    }
}
