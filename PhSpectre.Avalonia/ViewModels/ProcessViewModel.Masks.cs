using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using global::Avalonia.Media.Imaging;
using global::Avalonia.Platform;
using global::Avalonia.Threading;
using PhSpectre.Masking;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    private MasksViewModel? _masks;
    public MasksViewModel Masks => _masks ??= new MasksViewModel(this);

    private MaskSet? ActiveMasks => Masks.Value is { HasActive: true } set ? set : null;

    public MaskSet? MasksForCard() => ActiveMasks;

    private readonly MaskCache _maskCache = new();
    private readonly object _sourcesLock = new();
    private MaskSources? _sources;
    private Image<Rgb24>? _sourcesOf;
    private DispatcherTimer? _areaDelay;
    private bool _preparing;

    [ObservableProperty] private Bitmap? _maskTint;
    partial void OnMaskTintChanged(Bitmap? oldValue, Bitmap? newValue) => Services.Bitmaps.Retire(oldValue);
    partial void OnMaskTintChanged(Bitmap? value) => RedrawView();

    private MaskSources SourcesFor(Image<Rgb24> src)
    {
        lock (_sourcesLock)
        {
            if (!ReferenceEquals(_sourcesOf, src))
            {
                _sources = new MaskSources(src);
                _sourcesOf = src;
            }
            return _sources!;
        }
    }

    private void ForgetMaskSources()
    {
        lock (_sourcesLock)
        {
            _sources = null;
            _sourcesOf = null;
        }
        _maskCache.Clear();
        _areaDelay?.Stop();
        Masks.ForgetSelection();
        MaskTint = null;
    }

    public AiStatus StatusOf(MaskComponent component)
    {
        if (!MaskSources.NeedsAi(component)) return AiStatus.Ready;
        MaskSources? sources;
        lock (_sourcesLock) sources = ReferenceEquals(_sourcesOf, _source) ? _sources : null;
        return sources?.Status(component) ?? (MaskSources.CanRun(component) ? AiStatus.Pending : AiStatus.Unavailable);
    }

    internal void CommitMasks() => CommitNow();

    internal void MasksChanged(MaskCommit commit)
    {
        OnPropertyChanged(nameof(SuggestedExportName));
        if (commit == MaskCommit.Now) CommitNow();
        else if (commit == MaskCommit.Soon) CommitSoon();
        if (commit != MaskCommit.Live) LookChanged?.Invoke();
        ScheduleRender();
    }

    internal void MaskSelectionChanged()
    {
        if (!Masks.ShowTint || !LookIsMasks) MaskTint = null;
        ScheduleRender();
        RedrawView();
    }

    internal void RedrawView() => ViewChanged?.Invoke();

    // On a phone with the sheet closed a finger moves the picture, and nothing of the mask is drawn over it.
    public bool MaskToolsShown => LookIsMasks && (!PhoneStage || CompareHidden);

    // The selected mask, when its tint has to be drawn over the preview.
    private PhotoMask? TintedMask() => MaskToolsShown && Masks.ShowTint ? Masks.Selected : null;

    private void PrepareMasks()
    {
        if (_source is not { } src || Masks.Value is not { } set) return;
        var sources = SourcesFor(src);
        if (!sources.IsPending(set)) return;
        bool area = set.Items.SelectMany(m => m.Components).Any(c => c is AreaComponent && sources.Status(c) == AiStatus.Pending);
        if (!area) { _ = RunPreparation(); return; }
        _areaDelay ??= new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) =>
        {
            _areaDelay!.Stop();
            _ = RunPreparation();
        });
        _areaDelay.Stop();
        _areaDelay.Start();
    }

    private async Task RunPreparation()
    {
        if (_preparing || _source is not { } src || Masks.Value is not { } set) return;
        _preparing = true;
        bool added = false;
        try
        {
            var sources = SourcesFor(src);
            Masks.Refresh();
            added = await Task.Run(() => sources.Prepare(set));
            if (sources.TakeFailure() is { } failure) Services.AppLogger.LogError("Mask analysis failed", failure);
        }
        catch (Exception ex)
        {
            Services.AppLogger.LogError("Mask analysis failed", ex);
        }
        finally { _preparing = false; }
        Masks.Refresh();
        if (added || !ReferenceEquals(src, _source)) ScheduleRender();
    }

    public (int Width, int Height) SourceSize =>
        _fullSize.Width > 0 ? _fullSize : _source != null ? (_source.Width, _source.Height) : (1, 1);

    public double SourceAspect => (double)SourceSize.Width / Math.Max(1, SourceSize.Height);

    private GeometryMap FullMap()
    {
        var (w, h) = SourceSize;
        return GeometryMap.For(CurrentAdjustSettings(), w, h);
    }

    // The crop on screen, and its short side as a share of the photo's long side.
    internal (GeometryMap Map, float ShortSide) CropCentre()
    {
        var map = FullMap();
        return (map, (float)Math.Min(map.Width, map.Height) / Math.Max(map.SourceWidth, map.SourceHeight));
    }

    public bool IsPreparingMasks => _preparing;

    internal (MaskPlane Plane, int Width, int Height)? PlaneOf(PhotoMask mask)
    {
        if (_source is not { } src) return null;
        var map = GeometryMap.For(CurrentAdjustSettings(), src.Width, src.Height);
        return _maskCache.Plane(mask, map, SourcesFor(src)) is { } plane ? (plane, map.Width, map.Height) : null;
    }

    // Maps between source coordinates of the photo and the screen, and the screen length of one source pixel.
    public (Func<double, double, (double X, double Y)> ToScreen, Func<double, double, (double U, double V)> ToSource, double PixelSize)?
        ScreenMapping()
    {
        if (!HasPhoto) return null;
        var map = FullMap();
        var picture = Picture;
        var space = Space;
        var view = View;
        if (space.IsEmpty || picture.Size.Width <= 0) return null;
        return ((u, v) =>
        {
            var (x, y) = map.ToOutput(u, v);
            return view.ToScreen(space, (picture.Photo.X + x) / picture.Size.Width, (picture.Photo.Y + y) / picture.Size.Height);
        }, (sx, sy) =>
        {
            var (x, y) = view.ToImage(space, sx, sy);
            return map.ToSource(x * picture.Size.Width - picture.Photo.X, y * picture.Size.Height - picture.Photo.Y);
        }, space.Fit * view.Zoom);
    }

    private static unsafe Bitmap TintOf(MaskPlane? plane, int width, int height)
    {
        var bitmap = new WriteableBitmap(new global::Avalonia.PixelSize(width, height), new global::Avalonia.Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var buffer = bitmap.Lock();
        var start = (byte*)buffer.Address;
        for (int y = 0; y < height; y++)
        {
            var row = new Span<uint>(start + (long)y * buffer.RowBytes, width);
            row.Clear();
            if (plane == null || plane.IsEmpty || y < plane.Bounds.Top || y >= plane.Bounds.Bottom) continue;
            var alpha = plane.Row(y);
            var pixels = MemoryMarshal.AsBytes(row.Slice(plane.Bounds.X, plane.Bounds.Width));
            for (int x = 0; x < alpha.Length; x++)
            {
                int a = alpha[x] / 2;
                pixels[x * 4] = (byte)(40 * a / 255);
                pixels[x * 4 + 1] = (byte)(40 * a / 255);
                pixels[x * 4 + 2] = (byte)a;
                pixels[x * 4 + 3] = (byte)a;
            }
        }
        return bitmap;
    }
}
