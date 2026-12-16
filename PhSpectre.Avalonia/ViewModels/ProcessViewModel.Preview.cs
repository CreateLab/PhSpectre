using System;
using System.Threading;
using System.Threading.Tasks;
using PhSpectre.ColorGrading;
using PhSpectre.Masking;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Avalonia.ViewModels;

public partial class ProcessViewModel
{
    private static Image<Rgb24> RenderAll(Image<Rgb24> photo, GradeStack stack, PhotoFrame? frame, FilmLayer? film, PhotoAdjust? adjust,
        MaskSet? masks, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var developed = PhotoPipeline.Develop(photo, adjust, stack.IsEmpty ? null : stack, progress: progress, ct: ct, masks: masks);
        if (film == null && frame is not { IsNoOp: false }) return developed;
        using (developed)
            return film != null
                ? FilmFrameRenderer.Render(developed, film.Style, film.Meta, film.Number, film.LookName, film.Label)
                : frame!.Render(developed);
    }

    private bool _isRendering;
    public bool IsRendering
    {
        get => _isRendering;
        private set { if (_isRendering == value) return; _isRendering = value; OnPropertyChanged(); OnPropertyChanged(nameof(ShowBusy)); }
    }

    private Func<Task>? _pendingRender;
    private bool _renderPumping;
    private int _renderEpoch;

    private void EnqueueRender(Func<Task> job)
    {
        _pendingRender = job;
        if (_renderPumping) return;
        _renderPumping = true;
        _ = PumpRenders();
    }

    private async Task PumpRenders()
    {
        try { while (_pendingRender is { } job) { _pendingRender = null; await job(); } }
        finally { _renderPumping = false; }
    }

    private PhotoAdjust? _cropBaked;

    private const int CropDraftLongSide = 640;
    private bool _cropDraft;
    private Image<Rgb24>? _draftSource, _draftOf;
    private global::Avalonia.Threading.DispatcherTimer? _cropRefine;

    private Image<Rgb24> DraftSource(Image<Rgb24> src)
    {
        if (Math.Max(src.Width, src.Height) <= CropDraftLongSide) return src;
        if (!ReferenceEquals(_draftOf, src) || _draftSource == null)
        {
            double k = (double)CropDraftLongSide / Math.Max(src.Width, src.Height);
            _draftSource = src.Clone(x => x.Resize(Math.Max(1, (int)(src.Width * k)), Math.Max(1, (int)(src.Height * k))));
            _draftOf = src;
        }
        return _draftSource;
    }

    private void StartCropDraft()
    {
        _cropDraft = true;
        if (_cropRefine == null)
        {
            _cropRefine = new global::Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _cropRefine.Tick += RefineCrop;
        }
        _cropRefine.Stop();
        _cropRefine.Start();
    }

    private void RefineCrop(object? sender, EventArgs e)
    {
        _cropRefine?.Stop();
        _cropDraft = false;
        if (LookIsCrop) ScheduleRender();
    }

    private PhotoAdjust CropBaseAdjust()
    {
        var settings = CurrentAdjustSettings();
        return settings.ToneOnly() with
        {
            Sharpness = 0, Clarity = 0, Texture = 0, Dehaze = 0, Defringe = 0, Vignette = 0, Grain = 0, Glow = 0, Halation = 0,
            Distortion = settings.Distortion, KeystoneV = settings.KeystoneV, KeystoneH = settings.KeystoneH, Profile = settings.Profile
        };
    }

    private void ScheduleRender()
    {
        var src = _source;
        if (src == null) { _renderEpoch++; _pendingRender = null; return; }
        TrackSettings();
        var stack = BuildStack();
        var frame = CurrentFrame();
        var film = CurrentFilm(_loadedPath, useSettingsMetadata: true);
        var adjust = CurrentAdjust();
        var masks = ActiveMasks;
        var tinted = TintedMask();
        PrepareMasks();
        if (LookIsCrop)
        {
            var tone = _cropBaked = CropBaseAdjust();
            if (stack.IsEmpty && !tone.HasTone && !tone.HasLens && !tone.HasLensProfile) { _renderEpoch++; _pendingRender = null; CropBase = Original; IsRendering = false; return; }
            IsRendering = true;
            int ep = _renderEpoch;
            var basis = _cropDraft ? DraftSource(src) : src;
            EnqueueRender(() => RenderAsync(basis, stack, null, null, tone, ep, forCrop: true));
            return;
        }
        if (stack.IsEmpty && (frame == null || frame.IsNoOp) && film == null && adjust == null && masks == null && tinted == null)
        {
            _renderEpoch++; _pendingRender = null; Graded = null; MaskTint = null; IsRendering = false;
            LightsReady(ResultTileKey(), new LightLog());
            return;
        }
        IsRendering = true;
        int epoch = _renderEpoch;
        var key = ResultTileKey();
        EnqueueRender(() => RenderAsync(src, stack, frame, film, adjust, epoch, tiles: key, masks: masks, tinted: tinted));
    }


    private async Task RenderAsync(Image<Rgb24> src, GradeStack stack, PhotoFrame? frame, FilmLayer? film, PhotoAdjust? adjust, int epoch,
        bool forCrop = false, TileKey? tiles = null, MaskSet? masks = null, PhotoMask? tinted = null)
    {
        try
        {
            ImageHistogram? measured = null;
            Action<Image<Rgb24>>? measure = ShowHistogram && !forCrop ? img => measured = ImageHistogram.Compute(img) : null;
            var lights = new LightLog();
            global::Avalonia.Media.Imaging.Bitmap? tint = null;
            var shown = await Task.Run(() =>
            {
                // _source is replaced only on the UI thread and stale results are dropped, so reading it here is safe.
                using var graded = RenderPreview(src, stack, frame, film, adjust, masks, measure, lights);
                if (tinted != null)
                {
                    var map = GeometryMap.For(adjust ?? new PhotoAdjust(), src.Width, src.Height);
                    tint = TintOf(_maskCache.Plane(tinted, map, SourcesFor(src)), map.Width, map.Height);
                }
                return Services.Bitmaps.From(graded);
            });
            if (epoch != _renderEpoch || !(ReferenceEquals(src, _source) || ReferenceEquals(src, _draftSource))) { shown.Dispose(); tint?.Dispose(); return; }
            if (!forCrop && TintedMask() != null) MaskTint = tint;
            else
            {
                tint?.Dispose();
                if (!forCrop) MaskTint = null;
            }
            if (forCrop) CropBase = shown;
            else
            {
                _resultHistogram = measured;
                Graded = shown;
                LightsReady(tiles, lights);
            }
        }
        catch (ObjectDisposedException) { }
        catch (Exception ex)
        {
            // Thrown out of here it would end the pump and drop the render queued meanwhile.
            Services.AppLogger.LogError("Preview render failed", ex);
        }
        finally { if (_pendingRender == null) IsRendering = false; }
    }

    private readonly object _geomLock = new();
    private string? _geomKey;
    private Image<Rgb24>? _geomImg, _geomSrc;
    private string? _cleanKey;
    private Image<Rgb24>? _cleanImg, _cleanSrc;
    private (Image<Rgb24> Basis, PhotoAdjust Tone)? _tonedKey;
    private Image<Rgb24>? _tonedImg;
    private LightLog _tonedLights = new();

    private Image<Rgb24> RenderPreview(Image<Rgb24> src, GradeStack stack, PhotoFrame? frame, FilmLayer? film, PhotoAdjust? adjust,
        MaskSet? masks, Action<Image<Rgb24>>? measure, LightLog lights)
    {
        var geometry = adjust == null ? new PhotoAdjust() : adjust.WithoutTone().WithoutCleaning();
        var cleaning = adjust?.CleaningOnly() ?? new PhotoAdjust();
        var tone = adjust?.ToneOnly();
        Image<Rgb24> developed;
        lock (_geomLock)
        {
            var basis = src;
            if (!cleaning.IsNoOp || stack.Cleans)
            {
                var key = cleaning + "|" + (stack.Cleans ? LookCleaningKey(stack) : "");
                if (!ReferenceEquals(_cleanSrc, src) || key != _cleanKey)
                {
                    var skin = cleaning.NeedsMask || stack.SmoothsSkin ? SourcesFor(src).Skin(src) : null;
                    var cleaned = cleaning.Render(src, skin, stack.Cleans ? i => stack.Clean(i, skin: skin) : null);
                    _cleanImg?.Dispose();
                    _cleanImg = cleaned;
                    _cleanKey = key; _cleanSrc = src;
                    _geomSrc = null;
                }
                basis = _cleanImg!;
            }
            if (!geometry.IsNoOp)
            {
                var key = geometry.ToString();
                if (!ReferenceEquals(_geomSrc, basis) || key != _geomKey)
                {
                    _geomImg?.Dispose();
                    _geomImg = geometry.Render(basis);
                    _geomKey = key; _geomSrc = basis;
                }
                basis = _geomImg!;
            }
            if (masks == null)
            {
                _tonedImg?.Dispose();
                _tonedImg = null;
                _tonedKey = null;
                developed = tone is { HasTone: true } ? tone.Render(basis, frame: FramePart.Whole(lights)) : basis.Clone();
            }
            else
            {
                // Kept so that moving a mask or its sliders does not tone the whole frame again.
                var key = (basis, (tone ?? new PhotoAdjust()).WithoutFinish());
                if (_tonedImg == null || _tonedKey is not { } kept || !ReferenceEquals(kept.Basis, basis) || kept.Tone != key.Item2)
                {
                    var log = new LightLog();
                    var toned = key.Item2.HasTone ? key.Item2.Render(basis, frame: FramePart.Whole(log)) : basis.Clone();
                    _tonedImg?.Dispose();
                    (_tonedImg, _tonedKey, _tonedLights) = (toned, key, log);
                }
                lights.Add(_tonedLights);
                developed = _tonedImg.Clone();
            }
        }
        try
        {
            if (masks != null)
            {
                MaskRenderer.Apply(developed, masks, GeometryMap.For(geometry, src.Width, src.Height), SourcesFor(src), _maskCache);
                tone?.FinishInPlace(developed, 0, FramePart.Whole(lights));
            }
            stack.Apply(developed, clean: false, frame: FramePart.Whole(lights));
            measure?.Invoke(developed);
            if (film == null && frame is not { IsNoOp: false }) return developed;
            using (developed)
                return film != null
                    ? FilmFrameRenderer.Render(developed, film.Style, film.Meta, film.Number, film.LookName, film.Label)
                    : frame!.Render(developed);
        }
        catch
        {
            developed.Dispose();
            throw;
        }
    }

    private static string LookCleaningKey(GradeStack stack) =>
        $"{Id(stack.Preset)}:{stack.PresetStrength}:{stack.PresetEnabled}|{Id(stack.Saved)}:{stack.SavedStrength}:{stack.SavedEnabled}";

    private static int Id(object? layer) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(layer);
}
