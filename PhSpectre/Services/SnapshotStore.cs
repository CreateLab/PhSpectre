using System.Text.Json;

namespace PhSpectre.Services;

public sealed record EditSnapshot(string Name, DateTime CreatedUtc, PhotoEdit Edit);

public sealed class SnapshotStore
{
    public const int MaxPerPhoto = 20;
    public const int MaxPhotos = 2000;

    private readonly string _path;
    private readonly object _gate = new();
    private readonly Dictionary<string, List<EditSnapshot>> _items = [];
    private readonly Dictionary<string, DateTime> _touched = [];

    public SnapshotStore(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                foreach (var (key, list) in JsonSerializer.Deserialize<Dictionary<string, List<EditSnapshot>>>(File.ReadAllText(path)) ?? [])
                {
                    var clean = list.Where(s => s?.Edit?.Adjust != null && !string.IsNullOrWhiteSpace(s.Name)).ToList();
                    if (clean.Count > 0) _items[key] = clean;
                }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            SafeFiles.KeepUnreadable(path);
        }
    }

    public IReadOnlyList<EditSnapshot> Get(string key)
    {
        lock (_gate) return _items.TryGetValue(key, out var list) ? [.. list] : [];
    }

    public void Add(string key, string name, PhotoEdit edit)
    {
        lock (_gate)
        {
            if (!_items.TryGetValue(key, out var list)) _items[key] = list = [];
            list.Add(new EditSnapshot(name.Trim(), DateTime.UtcNow, edit));
            if (list.Count > MaxPerPhoto) list.RemoveRange(0, list.Count - MaxPerPhoto);
            _touched[key] = DateTime.UtcNow;
            if (_items.Count > MaxPhotos)
                foreach (var old in _items.Keys.Where(k => k != key).OrderBy(k => _touched.GetValueOrDefault(k)).Take(_items.Count - MaxPhotos).ToList())
                    _items.Remove(old);
            Save();
        }
    }

    public void Remove(string key, EditSnapshot snapshot)
    {
        lock (_gate)
        {
            if (!_items.TryGetValue(key, out var list) || !list.Remove(snapshot)) return;
            if (list.Count == 0) _items.Remove(key);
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
        }
    }
}
