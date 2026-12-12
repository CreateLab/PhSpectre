using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Masking;

public enum AiStatus { Pending, Ready, NotFound, Unavailable }

// The AI maps of one photo, in its own upright coordinates and taken from its colours before any editing.
public sealed class MaskSources : IMaskMaps
{
    public const float LeastCoverage = 0.005f;
    internal const int RasterSide = 4096;
    private const int EdgeSide = 640, KeptAreas = 6;
    private const float AreaMargin = 0.1f, AreaFeather = 0.02f;

    private readonly BackgroundBlur.Reduced _copy;
    private readonly Dictionary<MaskComponent, SourceRaster?> _rasters = [];
    private readonly List<MaskComponent> _areas = [];
    private readonly object _gate = new(), _work = new();
    private SkinMask? _skin;
    private bool _segmented;
    private Exception? _failure;

    public MaskSources(Image<Rgb24> photo, SkinMask? skin = null)
    {
        ArgumentNullException.ThrowIfNull(photo);
        var frame = photo.Frames.RootFrame;
        _copy = BackgroundBlur.Reduced.From(photo.Width, photo.Height, RasterSide, 3, (x, y) => frame.DangerousGetPixelRowMemory(y).Span[x]);
        _skin = skin;
        _segmented = skin != null;
    }

    public static bool NeedsAi(MaskComponent component) => component is PersonComponent or SkinComponent or SubjectComponent or AreaComponent;

    public static bool CanRun(MaskComponent component) => component switch
    {
        PersonComponent or SkinComponent => SkinRetouch.Segmenter != null,
        SubjectComponent or AreaComponent => SubjectSegmentation.Current != null,
        _ => true
    };

    public SkinMask? Skin(Image<Rgb24>? photo = null)
    {
        lock (_work)
        {
            if (_segmented) return _skin;
            if (SkinRetouch.Segmenter is { } segmenter)
            {
                if (photo != null) _skin = segmenter.Segment(photo);
                else
                {
                    using var own = Image.LoadPixelData<Rgb24>(_copy.Pixels, _copy.Width, _copy.Height);
                    _skin = segmenter.Segment(own);
                }
            }
            _segmented = true;
            return _skin;
        }
    }

    public SourceRaster? Raster(MaskComponent component)
    {
        lock (_gate) return _rasters.GetValueOrDefault(Key(component));
    }

    public AiStatus Status(MaskComponent component)
    {
        if (!NeedsAi(component)) return AiStatus.Ready;
        lock (_gate)
        {
            if (!_rasters.TryGetValue(Key(component), out var raster)) return CanRun(component) ? AiStatus.Pending : AiStatus.Unavailable;
            if (raster == null) return AiStatus.Unavailable;
            return raster.Bounds.IsEmpty ? AiStatus.NotFound : AiStatus.Ready;
        }
    }

    public bool IsPending(MaskSet set) => Missing(set).Any();

    public Exception? TakeFailure()
    {
        lock (_gate)
        {
            var failure = _failure;
            _failure = null;
            return failure;
        }
    }

    // Blocking; returns whether any map was added.
    public bool Prepare(MaskSet set, Image<Rgb24>? photo = null, CancellationToken ct = default)
    {
        bool added = false;
        foreach (var component in Missing(set).ToList())
        {
            ct.ThrowIfCancellationRequested();
            lock (_work)
            {
                var key = Key(component);
                lock (_gate) if (_rasters.ContainsKey(key)) continue;
                SourceRaster? raster;
                try { raster = Make(key, photo); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Kept as unavailable, so a failing model is not run again on every render of this photo.
                    raster = null;
                    lock (_gate) _failure = ex;
                }
                lock (_gate)
                {
                    _rasters[key] = raster;
                    if (key is AreaComponent)
                    {
                        _areas.Add(key);
                        if (_areas.Count > KeptAreas)
                        {
                            _rasters.Remove(_areas[0]);
                            _areas.RemoveAt(0);
                        }
                    }
                }
                added = true;
            }
        }
        return added;
    }

    private IEnumerable<MaskComponent> Missing(MaskSet set)
    {
        var wanted = set.Items.Where(m => m.Components.Count > 0).SelectMany(m => m.Components).Where(NeedsAi).Where(CanRun).Select(Key).Distinct();
        lock (_gate) return wanted.Where(k => !_rasters.ContainsKey(k)).ToList();
    }

    private static MaskComponent Key(MaskComponent component) => component with { Op = MaskOp.Add, Invert = false };

    private SourceRaster? Make(MaskComponent component, Image<Rgb24>? photo) => component switch
    {
        PersonComponent p => People(photo, s => Parts(s, p.Parts)),
        SkinComponent s => People(photo, r => Parts(r,
            ((s.Parts & SkinParts.Face) != 0 ? PersonParts.FaceSkin : 0) | ((s.Parts & SkinParts.Body) != 0 ? PersonParts.BodySkin : 0))),
        SubjectComponent => Subject(_copy),
        AreaComponent a => Area(a),
        _ => null
    };

    private SourceRaster? People(Image<Rgb24>? photo, Func<SegmentationResult, float[]> pick)
    {
        if (Skin(photo)?.Classes is not { } classes) return null;
        var background = classes[PersonClass.Background];
        double people = 0;
        foreach (var v in background) people += Math.Clamp(1f - v, 0f, 1f);
        if (people / background.Length < LeastCoverage) return SourceRaster.Nothing;
        return Refine(_copy, pick(classes), classes.Width, classes.Height);
    }

    internal static float[] Parts(SegmentationResult result, PersonParts parts)
    {
        var picked = new float[result.Width * result.Height];
        if (parts == PersonParts.All)
        {
            var background = result[PersonClass.Background];
            for (int i = 0; i < picked.Length; i++) picked[i] = 1f - background[i];
            return picked;
        }
        foreach (var (flag, which) in new[]
                 {
                     (PersonParts.Hair, PersonClass.Hair), (PersonParts.BodySkin, PersonClass.BodySkin),
                     (PersonParts.FaceSkin, PersonClass.FaceSkin), (PersonParts.Clothes, PersonClass.Clothes),
                     (PersonParts.Others, PersonClass.Others)
                 })
        {
            if ((parts & flag) == 0) continue;
            var plane = result[which];
            for (int i = 0; i < picked.Length; i++) picked[i] += plane[i];
        }
        return picked;
    }

    private static SourceRaster Refine(BackgroundBlur.Reduced copy, float[] coarse, int width, int height)
    {
        var edge = BackgroundBlur.EdgeModel.Fit(copy.Shrink(EdgeSide), coarse, width, height);
        var values = new byte[copy.Width * copy.Height];
        Parallel.For(0, copy.Height, y =>
        {
            for (int x = 0; x < copy.Width; x++)
                values[y * copy.Width + x] = (byte)(edge.Alpha((x + 0.5) / copy.Width, (y + 0.5) / copy.Height,
                    copy.Pixels[y * copy.Width + x]) * 255f + 0.5f);
        });
        return new SourceRaster(values, copy.Width, copy.Height);
    }

    private static SourceRaster? Subject(BackgroundBlur.Reduced copy)
    {
        if (SubjectSegmentation.Current is not { } segmenter) return null;
        using var image = Image.LoadPixelData<Rgb24>(copy.Pixels, copy.Width, copy.Height);
        if (segmenter.Segment(image) is not { } map) return null;
        double covered = 0;
        foreach (var v in map.Values) covered += Math.Clamp(v, 0f, 1f);
        return covered / map.Values.Length < LeastCoverage ? SourceRaster.Nothing : Refine(copy, map.Values, map.Width, map.Height);
    }

    private SourceRaster? Area(AreaComponent area)
    {
        var inside = Pixels(area.Left, area.Top, area.Right, area.Bottom);
        float across = (area.Right - area.Left) * AreaMargin, down = (area.Bottom - area.Top) * AreaMargin;
        var around = Pixels(area.Left - across, area.Top - down, area.Right + across, area.Bottom + down);
        var crop = Crop(around);
        if (Subject(crop) is not { } found) return null;
        if (found.Bounds.IsEmpty) return SourceRaster.Nothing;

        float feather = Math.Max(1f, AreaFeather * Math.Min(_copy.Width, _copy.Height));
        var values = new byte[inside.Width * inside.Height];
        Parallel.For(0, inside.Height, y =>
        {
            int py = inside.Y + y;
            for (int x = 0; x < inside.Width; x++)
            {
                int px = inside.X + x;
                // An edge of the area that lies on the edge of the photo stays hard.
                float near = float.MaxValue;
                if (inside.Left > 0) near = Math.Min(near, px - inside.Left + 0.5f);
                if (inside.Top > 0) near = Math.Min(near, py - inside.Top + 0.5f);
                if (inside.Right < _copy.Width) near = Math.Min(near, inside.Right - px - 0.5f);
                if (inside.Bottom < _copy.Height) near = Math.Min(near, inside.Bottom - py - 0.5f);
                float value = found.At((px - around.X + 0.5) / around.Width, (py - around.Y + 0.5) / around.Height);
                values[y * inside.Width + x] = (byte)(value * ToneMath.Smooth(0f, 1f, near / feather) * 255f + 0.5f);
            }
        });
        return new SourceRaster(values, inside.Width, inside.Height, new RectangleF((float)inside.X / _copy.Width,
            (float)inside.Y / _copy.Height, (float)inside.Width / _copy.Width, (float)inside.Height / _copy.Height));
    }

    private Rectangle Pixels(float left, float top, float right, float bottom)
    {
        int x0 = Math.Clamp((int)MathF.Floor(left * _copy.Width), 0, _copy.Width - 1);
        int y0 = Math.Clamp((int)MathF.Floor(top * _copy.Height), 0, _copy.Height - 1);
        int x1 = Math.Clamp((int)MathF.Ceiling(right * _copy.Width), x0 + 1, _copy.Width);
        int y1 = Math.Clamp((int)MathF.Ceiling(bottom * _copy.Height), y0 + 1, _copy.Height);
        return new Rectangle(x0, y0, x1 - x0, y1 - y0);
    }

    private BackgroundBlur.Reduced Crop(Rectangle part)
    {
        var pixels = new Rgb24[part.Width * part.Height];
        for (int y = 0; y < part.Height; y++)
            Array.Copy(_copy.Pixels, (part.Y + y) * _copy.Width + part.X, pixels, y * part.Width, part.Width);
        return new BackgroundBlur.Reduced(pixels, part.Width, part.Height);
    }
}
