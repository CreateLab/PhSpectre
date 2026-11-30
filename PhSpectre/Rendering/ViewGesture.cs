namespace PhSpectre.Rendering;

public enum GestureStep { None, Pan, Pinch, ToolBegin, ToolMove, ToolEnd, ToolCancel }

public readonly record struct Gesture(GestureStep Step, double X = 0, double Y = 0, double Dx = 0, double Dy = 0, double Scale = 1);

// One pointer pans or drives a tool, a second one takes the tool away and pinches.
public sealed class ViewGesture
{
    private readonly List<(int Id, double X, double Y)> _pointers = [];
    private bool _tool;

    public bool IsActive => _pointers.Count > 0;

    public Gesture Down(int id, double x, double y, bool tool)
    {
        if (_pointers.Count >= 2 || _pointers.Any(p => p.Id == id)) return default;
        _pointers.Add((id, x, y));
        if (_pointers.Count == 1)
        {
            _tool = tool;
            return tool ? new Gesture(GestureStep.ToolBegin, x, y) : default;
        }
        if (!_tool) return default;
        _tool = false;
        return new Gesture(GestureStep.ToolCancel);
    }

    public Gesture Move(int id, double x, double y)
    {
        int at = _pointers.FindIndex(p => p.Id == id);
        if (at < 0) return default;
        var before = _pointers[at];
        if (_pointers.Count == 1)
        {
            _pointers[at] = (id, x, y);
            return new Gesture(_tool ? GestureStep.ToolMove : GestureStep.Pan, x, y, x - before.X, y - before.Y);
        }
        var other = _pointers[1 - at];
        _pointers[at] = (id, x, y);
        double old = Distance(before.X - other.X, before.Y - other.Y), now = Distance(x - other.X, y - other.Y);
        return new Gesture(GestureStep.Pinch, (x + other.X) / 2, (y + other.Y) / 2,
            (x - before.X) / 2, (y - before.Y) / 2, old > 1 && now > 1 ? now / old : 1);

        static double Distance(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);
    }

    public Gesture Up(int id)
    {
        int at = _pointers.FindIndex(p => p.Id == id);
        if (at < 0) return default;
        var (_, x, y) = _pointers[at];
        _pointers.RemoveAt(at);
        if (!_tool) return default;
        _tool = false;
        return new Gesture(GestureStep.ToolEnd, x, y);
    }

    public Gesture Cancel()
    {
        _pointers.Clear();
        if (!_tool) return default;
        _tool = false;
        return new Gesture(GestureStep.ToolCancel);
    }
}
