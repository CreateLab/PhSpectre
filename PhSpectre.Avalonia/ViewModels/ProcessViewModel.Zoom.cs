using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::Avalonia.Media.Imaging;
using global::Avalonia.Threading;
using PhSpectre.ColorGrading;
using PhSpectre.Localization;
using PhSpectre.Masking;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Avalonia.ViewModels;

// The shown picture in full-resolution pixels, and where the developed photo sits inside it.
public readonly record struct ShownPicture(Size Size, Rectangle Photo);

public partial class ProcessViewModel
{
    private static readonly long TileBudget = (OperatingSystem.IsAndroid() ? 96L : 192L) * 1024 * 1024;

    private sealed class FullPhoto(string path)
    {
        public readonly string Path = path;
        public Image<Rgb24>? Photo;
        public NoiseReduction.NoiseProfile? Noise;
        public MaskSources? Sources;
        public readonly AiTileCache AiTiles = new();
        public readonly MaskCache Masks = new();
        public bool Released;

        public void Release()
        {
            lock (this)
            {
                Released = true;
                Photo?.Dispose(); Photo = null;
            }
        }
    }

    private sealed record Tile(Bitmap Bitmap, bool Final);

    private sealed record TileKey(string Path, bool Original, PhotoAdjust Adjust, string Look, MaskSet? Masks = null);

    private FullPhoto? _full;
    private TileCache<Tile>? _tileCache;
    private TileCache<Tile> TileStore => _tileCache ??= new(TileBudget, t => Services.Bitmaps.Retire(t.Bitmap));
    private TileKey? _tileKey;
    private (TileKey Key, LightLog Lights)? _lights;
    private CancellationTokenSource? _tileCancel;
    private DispatcherTimer? _tileDelay, _releaseTimer;
    private bool _tilesRunning;
    private PhotoAdjust _viewGeometry = new();

    public bool PanHeld { get; set; }

    private ViewState _view = ViewState.Fitted;
    private ViewSpace _viewport;

    public event Action? ViewChanged;

    public ViewState View
    {
        get => _view;
        private set
        {
            if (_view == value) return;
            _view = value;
            OnPropertyChanged(nameof(IsZoomed)); OnPropertyChanged(nameof(ShowZoom));
            OnPropertyChanged(nameof(ZoomText));
            ViewChanged?.Invoke();
            RaiseSplit();
            TrackRelease();
            PumpTiles();
        }
    }

    public bool IsZoomed => !View.IsFitted;
    public bool ShowZoom => IsZoomed && ShowPhotoView;

    public string ZoomText
    {
        get
        {
            var space = Space;
            return space.IsEmpty ? "" : $"{space.Fit * View.Zoom * space.Scaling * 100:0}%";
        }
    }

    private string _tileStatus = "";
    public string BusyText => _tileStatus.Length > 0 ? _tileStatus : Loc.T("Updating…");
    public bool ShowBusy => IsRendering || _tileStatus.Length > 0;

    private void SetTileStatus(string status)
    {
        if (_tileStatus == status) return;
        _tileStatus = status;
        OnPropertyChanged(nameof(BusyText)); OnPropertyChanged(nameof(ShowBusy));
    }

    public ShownPicture Picture => PictureOf(ShowOriginal);

    private ShownPicture PictureOf(bool original)
    {
        var (w, h) = _fullSize.Width > 0 ? _fullSize : _source != null ? (_source.Width, _source.Height) : (0, 0);
        if (w <= 0 || h <= 0) return default;
        if (original) return new(new Size(w, h), new Rectangle(0, 0, w, h));
        var (ow, oh) = CurrentAdjustSettings().OutputSize(w, h);
        if (CurrentFilm(_loadedPath, useSettingsMetadata: true) is { } film)
        {
            var (cw, ch, x, y) = FilmFrameRenderer.Layout(film.Style, ow, oh);
            return new(new Size(cw, ch), new Rectangle(x, y, ow, oh));
        }
        if (CurrentFrame() is { IsNoOp: false } frame)
        {
            var (cw, ch, x, y) = frame.Layout(ow, oh);
            return new(new Size(cw, ch), new Rectangle(x, y, ow, oh));
        }
        return new(new Size(ow, oh), new Rectangle(0, 0, ow, oh));
    }

    private ViewSpace SpaceFor(ShownPicture picture) =>
        _viewport with { ImageWidth = picture.Size.Width, ImageHeight = picture.Size.Height };

    public ViewSpace Space => SpaceFor(Picture) is var space && StageMargin is var m
        ? space with { MarginLeft = m.Left, MarginTop = m.Top, MarginRight = m.Right, MarginBottom = m.Bottom }
        : space;

    public void SetViewport(double width, double height, double scaling)
    {
        _viewport = new ViewSpace(width, height, 0, 0, Scaling: scaling);
        View = IsZoomed ? View.Clamped(Space) : View;
        ViewChanged?.Invoke();
        PumpTiles();
    }

    public void ZoomAt(double zoom, double x, double y) => View = View.ZoomAt(Space, zoom, x, y);

    public void PanView(double dx, double dy)
    {
        if (IsZoomed) View = View.Pan(Space, dx, dy);
    }

    public void ToggleZoom(double x, double y) => View = IsZoomed ? ViewState.Fitted : View.ZoomAt(Space, Space.ActualZoom, x, y);

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void FitView() => View = ViewState.Fitted;

    public IEnumerable<(Rectangle At, Bitmap Bitmap)> Tiles => TileStore.Tiles.Select(t => (t.At, t.Tile.Bitmap));

    public bool NeedsTiles
    {
        get
        {
            if (!IsZoomed || !ShowPhotoView || Shown is not { } shown) return false;
            var space = Space;
            return !space.IsEmpty && space.ImageWidth * space.Fit * View.Zoom * space.Scaling > shown.PixelSize.Width * 1.05;
        }
    }

    private void KeepPlaceOnCompare()
    {
        if (!IsZoomed || _fullSize.Width <= 0) return;
        var (before, after) = (PictureOf(!ShowOriginal), PictureOf(ShowOriginal));
        var map = GeometryMap.For(CurrentAdjustSettings(), _fullSize.Width, _fullSize.Height);
        double px = View.X * before.Size.Width - before.Photo.X, py = View.Y * before.Size.Height - before.Photo.Y;
        double x, y;
        if (ShowOriginal)
        {
            var (u, v) = map.ToSource(px, py);
            (x, y) = (u * after.Photo.Width, v * after.Photo.Height);
        }
        else (x, y) = map.ToOutput(px / before.Photo.Width, py / before.Photo.Height);
        var space = Space;
        var was = space with { ImageWidth = before.Size.Width, ImageHeight = before.Size.Height };
        View = new ViewState(View.Zoom * was.Fit / space.Fit, (after.Photo.X + x) / after.Size.Width, (after.Photo.Y + y) / after.Size.Height)
            .Clamped(space);
    }

    private TileKey? CurrentTileKey() =>
        ShowOriginal && _loadedPath != null ? new(_loadedPath, true, new PhotoAdjust(), "") : ResultTileKey();

    private TileKey? ResultTileKey()
    {
        if (_loadedPath == null) return null;
        var look = $"{_presetEntry?.Id}:{PresetEnabled}:{PresetStrength}|{_lutEntry?.Id}:{LutEnabled}:{LutStrength}"
                   + $"|{_savedEntry?.Id}:{SavedEnabled}:{SavedStrength}";
        return new(_loadedPath, false, CurrentAdjustSettings(), look, ActiveMasks);
    }

    private void TrackSettings()
    {
        var geometry = CurrentAdjustSettings().WithoutTone().WithoutCleaning();
        if (geometry != _viewGeometry)
        {
            _viewGeometry = geometry;
            View = ViewState.Fitted;
        }
        var key = CurrentTileKey();
        if (key == _tileKey) { ViewChanged?.Invoke(); return; }
        _tileKey = key;
        _tileCancel?.Cancel();
        TileStore.Clear();
        ViewChanged?.Invoke();
        _tileDelay ??= new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) =>
        {
            _tileDelay!.Stop();
            PumpTiles();
        });
        _tileDelay.Stop();
        _tileDelay.Start();
    }

    private void LightsReady(TileKey? key, LightLog lights)
    {
        if (key == null) return;
        _lights = (key, lights);
        PumpTiles();
    }

    private void ResetView()
    {
        _tileCancel?.Cancel();
        TileStore.Clear();
        _tileKey = null;
        _lights = null;
        View = ViewState.Fitted;
        DropFullPhoto();
        ViewChanged?.Invoke();
    }

    private void DropFullPhoto()
    {
        _releaseTimer?.Stop();
        _tileCancel?.Cancel();
        var old = _full;
        _full = null;
        if (old != null) _ = Task.Run(old.Release);
    }

    private void TrackRelease()
    {
        if (IsZoomed) { _releaseTimer?.Stop(); return; }
        if (_full == null) return;
        _releaseTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(20), DispatcherPriority.Background, (_, _) =>
        {
            TileStore.Clear();
            DropFullPhoto();
            ViewChanged?.Invoke();
        });
        _releaseTimer.Stop();
        _releaseTimer.Start();
    }

    private async void PumpTiles()
    {
        if (_tilesRunning) return;
        _tilesRunning = true;
        try
        {
            while (await RenderNextTile()) { }
        }
        finally
        {
            _tilesRunning = false;
            SetTileStatus("");
        }
    }

    private async Task<bool> RenderNextTile()
    {
        if (_tileDelay is { IsEnabled: true } || _tileKey is not { } key || !NeedsTiles) return false;
        // Glow and halation of a tile come from the whole-frame preview of the same settings.
        var lights = key.Original ? new LightLog() : _lights is { } ready && ready.Key == key ? ready.Lights : null;
        if (lights == null) return false;
        var picture = Picture;
        var space = Space;
        var seen = View.Visible(space);
        var photo = picture.Photo;
        var inPhoto = RectangleF.Intersect(new RectangleF(
                (seen.X * picture.Size.Width - photo.X) / photo.Width, (seen.Y * picture.Size.Height - photo.Y) / photo.Height,
                seen.Width * picture.Size.Width / photo.Width, seen.Height * picture.Size.Height / photo.Height),
            new RectangleF(0, 0, 1, 1));
        var wanted = TileGrid.Visible(inPhoto, photo.Size);

        var look = key.Original ? new GradeStack() : BuildStack();
        float ai = !key.Original && AiDenoiser.Current != null ? AiStrength(key.Adjust, look) : 0f;
        Rectangle? next = null;
        bool final = false;
        foreach (var at in wanted)
            if (!TileStore.TryGet(at, out _)) { next = at; final = ai <= 0f; break; }
        if (next == null && ai > 0f)
            foreach (var at in wanted)
                if (TileStore.TryGet(at, out var tile) && !tile.Final) { next = at; final = true; break; }
        if (next is not { } area) return false;

        if (_full?.Path != key.Path)
        {
            DropFullPhoto();
            _full = new FullPhoto(key.Path);
        }
        var full = _full;
        if (_tileCancel is null or { IsCancellationRequested: true }) _tileCancel = new CancellationTokenSource();
        var token = _tileCancel.Token;
        SetTileStatus(full.Photo == null ? Loc.T("Loading the full photo…") : final && ai > 0f ? Loc.T("Denoising…") : Loc.T("Updating…"));
        try
        {
            float strength = final ? ai : 0f;
            var bitmap = await Task.Run(() => RenderTile(full, key, look, lights, area, strength, token), token);
            if (bitmap == null) return false;
            if (key != _tileKey || !ReferenceEquals(full, _full)) { bitmap.Dispose(); return true; }
            TileStore.Add(area, new Tile(bitmap, final), (long)area.Width * area.Height * 4, wanted);
            ViewChanged?.Invoke();
            if (ai > 0f) OnPropertyChanged(nameof(ShowAiDenoise));
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return true; }
        catch (Exception ex)
        {
            Services.AppLogger.LogError(ex is AiDenoiseException ? "AI denoise failed" : "Zoomed view failed", ex);
            if (ex is AiDenoiseException) { OnPropertyChanged(nameof(ShowAiDenoise)); return AiDenoiser.Current?.State != AiDenoiseState.Available; }
            return false;
        }
    }

    private static Bitmap? RenderTile(FullPhoto full, TileKey key, GradeStack look, LightLog lights, Rectangle area, float ai,
        CancellationToken ct)
    {
        lock (full)
        {
            if (full.Released) return null;
            var photo = full.Photo ??= Services.FastDecode.LoadUpright(full.Path);
            ct.ThrowIfCancellationRequested();
            if (key.Original)
            {
                using var piece = photo.Clone(c => c.Crop(area));
                return Services.Bitmaps.From(piece);
            }
            var adjust = key.Adjust;
            bool needsSkin = adjust.NeedsMask || look.SmoothsSkin;
            if (needsSkin || key.Masks != null) full.Sources ??= new MaskSources(photo);
            var skin = needsSkin ? full.Sources!.Skin(photo) : null;
            if (key.Masks != null) full.Sources!.Prepare(key.Masks, photo, ct);
            if (full.Noise == null && (adjust.HasCleaning || look.Cleans)) full.Noise = NoiseReduction.Measure(photo);
            var job = new PartJob(adjust, look)
            {
                Masks = key.Masks, Maps = full.Sources, MaskCache = full.Masks, Lights = lights, Noise = full.Noise, Skin = skin,
                AiDenoise = ai, AiTiles = full.AiTiles
            };
            using var result = PhotoPart.Render(photo, area, job, ct);
            return Services.Bitmaps.From(result);
        }
    }
}
