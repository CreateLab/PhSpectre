using SixLabors.ImageSharp;

namespace PhSpectre.Rendering;

public static class TileGrid
{
    public const int Side = 768;

    // The tiles that cover the visible share (0..1) of the picture, nearest to its middle first.
    public static IReadOnlyList<Rectangle> Visible(RectangleF visible, Size picture)
    {
        if (picture.Width <= 0 || picture.Height <= 0 || visible.Width <= 0 || visible.Height <= 0) return [];
        int left = Math.Clamp((int)(visible.Left * picture.Width), 0, picture.Width - 1) / Side;
        int top = Math.Clamp((int)(visible.Top * picture.Height), 0, picture.Height - 1) / Side;
        int right = Math.Clamp((int)Math.Ceiling(visible.Right * picture.Width) - 1, 0, picture.Width - 1) / Side;
        int bottom = Math.Clamp((int)Math.Ceiling(visible.Bottom * picture.Height) - 1, 0, picture.Height - 1) / Side;
        double cx = (visible.Left + visible.Right) / 2.0 * picture.Width, cy = (visible.Top + visible.Bottom) / 2.0 * picture.Height;

        var tiles = new List<Rectangle>();
        for (int y = top; y <= bottom; y++)
        for (int x = left; x <= right; x++)
            tiles.Add(new Rectangle(x * Side, y * Side,
                Math.Min(Side, picture.Width - x * Side), Math.Min(Side, picture.Height - y * Side)));
        return tiles.OrderBy(t => Math.Pow(t.X + t.Width / 2.0 - cx, 2) + Math.Pow(t.Y + t.Height / 2.0 - cy, 2)).ToList();
    }
}

public sealed class TileCache<T>(long budget, Action<T> evicted) where T : class
{
    private readonly List<(Rectangle At, T Tile, long Bytes)> _tiles = [];
    private long _used;

    public IEnumerable<(Rectangle At, T Tile)> Tiles => _tiles.Select(t => (t.At, t.Tile));

    public bool TryGet(Rectangle at, out T tile)
    {
        int found = _tiles.FindIndex(t => t.At == at);
        if (found < 0)
        {
            tile = null!;
            return false;
        }
        var item = _tiles[found];
        _tiles.RemoveAt(found);
        _tiles.Add(item);
        tile = item.Tile;
        return true;
    }

    public void Add(Rectangle at, T tile, long bytes, IReadOnlyCollection<Rectangle>? keep = null)
    {
        Remove(at);
        _tiles.Add((at, tile, bytes));
        _used += bytes;
        for (int i = 0; _used > budget && i < _tiles.Count - 1;)
        {
            if (keep != null && keep.Contains(_tiles[i].At)) { i++; continue; }
            Drop(i);
        }
    }

    public void Remove(Rectangle at)
    {
        int found = _tiles.FindIndex(t => t.At == at);
        if (found >= 0) Drop(found);
    }

    public void Clear()
    {
        while (_tiles.Count > 0) Drop(_tiles.Count - 1);
    }

    private void Drop(int index)
    {
        var item = _tiles[index];
        _tiles.RemoveAt(index);
        _used -= item.Bytes;
        evicted(item.Tile);
    }
}
