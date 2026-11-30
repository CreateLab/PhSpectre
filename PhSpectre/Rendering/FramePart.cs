using SixLabors.ImageSharp;

namespace PhSpectre.Rendering;

// Glow and halation of a whole-frame render, kept so that parts of the same frame look the same.
public sealed class LightLog
{
    internal List<LightMap> Maps { get; } = [];

    public void Add(LightLog other) => Maps.AddRange(other.Maps);
}

public sealed class FramePart
{
    private readonly LightLog _log;
    private int _next;

    private FramePart(LightLog log, Rectangle area, Size frame, bool records)
    {
        _log = log;
        (Area, Frame, Records) = (area, frame, records);
    }

    internal bool Records { get; }
    internal Rectangle Area { get; }
    internal Size Frame { get; }

    public static FramePart Whole(LightLog log) => new(log, default, default, true);

    public static FramePart Of(Rectangle area, Size frame, LightLog log) => new(log, area, frame, false);

    internal void Record(LightMap map) => _log.Maps.Add(map);

    internal LightMap? Replay() => _next < _log.Maps.Count ? _log.Maps[_next++] : null;
}
