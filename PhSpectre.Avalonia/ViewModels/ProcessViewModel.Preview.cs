using PhSpectre.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using global::Avalonia.Media.Imaging;
using global::Avalonia.Threading;
using PhSpectre.ColorGrading;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Avalonia.ViewModels;

// The live preview.
public partial class ProcessViewModel
{
    // Develops the photo, then frames it. Takes over `photo`. `beforeFrame` sees the picture without the frame.
    private static Image<Rgb24> RenderAll(Image<Rgb24> photo, GradeStack stack, PhotoFrame? frame, FilmLayer? film, PhotoAdjust? adjust)
    {
        var developed = PhotoPipeline.Develop(photo, adjust, stack.IsEmpty ? null : stack);
        if (film == null && frame is not { IsNoOp: false }) return developed;
        using (developed)
            return film != null
                ? FilmFrameRenderer.Render(developed, film.Style, film.Meta, film.Number, film.LookName, film.Label)
                : frame!.Render(developed);
    }

    // Live preview
    private bool _isRendering;
    /// <summary>A preview render is in flight (shown as an "Updating…" chip so a slow phone doesn't look frozen).</summary>
    public bool IsRendering { get => _isRendering; private set { if (_isRendering == value) return; _isRendering = value; OnPropertyChanged(); } }

    // One render at a time with only the newest queued, so a dragged slider shows every frame it can. UI thread
    // only.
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

    private void ScheduleRender()
    {
        var src = _source;
        if (src == null) { _renderEpoch++; _pendingRender = null; return; }
        if (IsDetailActive) { ScheduleDetail(); return; }
        var stack = BuildStack();
        var frame = CurrentFrame();
        var film = CurrentFilm(_loadedPath, useSettingsMetadata: true);
        var adjust = CurrentAdjust();
        if (LookIsCrop)
        {
            // Crop view: exposure and Look, but no geometry, frame or film.
            var tone = CurrentAdjustSettings().ToneOnly() with { Sharpness = 0, Vignette = 0, Grain = 0, Glow = 0, Halation = 0 };
            if (stack.IsEmpty && !tone.HasTone) { _renderEpoch++; _pendingRender = null; CropBase = Original; IsRendering = false; return; }
            IsRendering = true;
            int ep = _renderEpoch;
            EnqueueRender(() => RenderAsync(src, stack, null, null, tone, ep, forCrop: true));
            return;
        }
        if (stack.IsEmpty && (frame == null || frame.IsNoOp) && film == null && adjust == null) { _renderEpoch++; _pendingRender = null; Graded = null; IsRendering = false; return; }
        IsRendering = true;
        int epoch = _renderEpoch;
        EnqueueRender(() => RenderAsync(src, stack, frame, film, adjust, epoch));
    }

    private async Task RenderAsync(Image<Rgb24> src, GradeStack stack, PhotoFrame? frame, FilmLayer? film, PhotoAdjust? adjust, int epoch, bool forCrop = false)
    {
        try
        {
            ImageHistogram? measured = null;
            Action<Image<Rgb24>>? measure = ShowHistogram && !forCrop ? img => measured = ImageHistogram.Compute(img) : null;
            var shown = await Task.Run(() =>
            {
                // _source is only replaced on the UI thread and stale results are dropped, so reading it here is
                // safe.
                using var graded = RenderPreview(src, stack, frame, film, adjust, measure);
                return Services.Bitmaps.From(graded);
            });
            if (epoch != _renderEpoch || !ReferenceEquals(src, _source)) { shown.Dispose(); return; }
            if (forCrop) CropBase = shown; else { _resultHistogram = measured; Graded = shown; }
        }
        catch (ObjectDisposedException) { } // photo changed mid-render
        finally { if (_pendingRender == null) IsRendering = false; }
    }

    // Cleaning and geometry are slow and rarely change, so each result is cached.
    private readonly object _geomLock = new();
    private string? _geomKey;
    private Image<Rgb24>? _geomImg, _geomSrc;
    private string? _cleanKey;
    private Image<Rgb24>? _cleanImg, _cleanSrc;
    private SkinMask? _skinMask;
    private Image<Rgb24>? _skinSrc;

    // Segmentation runs once per photo. Call under _geomLock.
    private SkinMask? PreviewSkin(Image<Rgb24> src)
    {
        if (!ReferenceEquals(_skinSrc, src)) { _skinMask = SkinRetouch.Segmenter?.Segment(src); _skinSrc = src; }
        return _skinMask;
    }

    // Returns a new image of the preview's size.
    private Image<Rgb24> RenderPreview(Image<Rgb24> src, GradeStack stack, PhotoFrame? frame, FilmLayer? film, PhotoAdjust? adjust,
        Action<Image<Rgb24>>? measure)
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
                // The Look's cleaning does not depend on the sliders below it, so it is cached with theirs.
                var key = cleaning + "|" + (stack.Cleans ? LookCleaningKey(stack) : "");
                if (!ReferenceEquals(_cleanSrc, src) || key != _cleanKey)
                {
                    var skin = cleaning.NeedsMask || stack.SmoothsSkin ? PreviewSkin(src) : null;
                    var cleaned = cleaning.Render(src, skin, stack.Cleans ? i => stack.Clean(i, skin: skin) : null);
                    _cleanImg?.Dispose();
                    _cleanImg = cleaned;
                    _cleanKey = key; _cleanSrc = src;
                    _geomSrc = null; // Cut from the previous cleaned picture.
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
            developed = tone is { HasTone: true } ? tone.Render(basis) : basis.Clone();
        }
        try
        {
            stack.Apply(developed, clean: false);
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

    // What the Look's cleaning depends on: the preset or the saved look, and how strong it is.
    private static string LookCleaningKey(GradeStack stack) =>
        $"{Id(stack.Preset)}:{stack.PresetStrength}:{stack.PresetEnabled}|{Id(stack.Saved)}:{stack.SavedStrength}:{stack.SavedEnabled}";

    private static int Id(object? layer) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(layer);
}
