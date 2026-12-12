using PhSpectre.Localization;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Avalonia.Models;
using PhSpectre.Avalonia.Services;
using PhSpectre.Rendering;
using PhSpectre.Services;

namespace PhSpectre.Avalonia.ViewModels;

public partial class StackViewModel : ObservableObject
{
    private readonly SettingsViewModel _settings;

    public StackViewModel(SettingsViewModel settings)
    {
        _settings = settings;
        Frames.CollectionChanged += (_, _) => RaiseFramesChanged();
    }

    public ObservableCollection<FileEntry> Frames { get; } = new();

    public Func<Task<IReadOnlyList<string>>>? PickFramesAsync { get; set; }
    public Func<IReadOnlyList<string>, string>? ResultPathFor { get; set; }
    public Func<string, Task>? OpenResultAsync { get; set; }

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _errorText = "";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _detailText = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isCancelling;
    [ObservableProperty] private bool _autoSelect = true;

    private CancellationTokenSource? _cts;

    public string PercentText => $"{Progress * 100:0}%";

    partial void OnProgressChanged(double value) => OnPropertyChanged(nameof(PercentText));

    [RelayCommand]
    private void Cancel()
    {
        if (!IsBusy || _cts == null) return;
        IsCancelling = true;
        StatusText = Loc.T("Cancelling…");
        _cts.Cancel();
    }
    [ObservableProperty] private double _keepPercent = 60;
    [ObservableProperty] private double _strength = 24;
    [ObservableProperty] private double _radius = 3;
    [ObservableProperty] private bool _align = true;

    public string KeepText => $"{KeepPercent:0}%";
    public string StrengthText => $"{Strength:0}";
    public string RadiusText => $"{Radius:0}";

    partial void OnKeepPercentChanged(double value) => OnPropertyChanged(nameof(KeepText));
    partial void OnStrengthChanged(double value) => OnPropertyChanged(nameof(StrengthText));
    partial void OnRadiusChanged(double value) => OnPropertyChanged(nameof(RadiusText));

    [RelayCommand]
    private void ResetOptions()
    {
        AutoSelect = true; KeepPercent = 60; Strength = 24; Radius = 3; Align = true;
    }

    public bool HasFrames => Frames.Count > 0;
    public bool IsEmpty => Frames.Count == 0;
    public bool CanRun => Frames.Count >= 2 && !IsBusy;
    public bool HasError => ErrorText.Length > 0;

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanRun));
        RunCommand.NotifyCanExecuteChanged();
    }

    partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));

    private void RaiseFramesChanged()
    {
        OnPropertyChanged(nameof(HasFrames));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CanRun));
        RunCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private async Task AddFramesAsync()
    {
        if (PickFramesAsync == null || IsBusy) return;
        var paths = await PickFramesAsync();
        ErrorText = "";
        foreach (var path in paths)
        {
            if (Frames.Any(f => string.Equals(f.FullPath, path, StringComparison.OrdinalIgnoreCase))) continue;
            var entry = new FileEntry(Path.GetFileName(path), path);
            Frames.Add(entry);
            _ = LoadThumbnailAsync(entry);
        }
    }

    private static async Task LoadThumbnailAsync(FileEntry entry)
    {
        try
        {
            entry.ThumbnailBitmap = await Task.Run(() =>
            {
                using var ms = ImageLoader.LoadThumbnail(entry.FullPath, 160, 160);
                return new Bitmap(ms);
            });
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException) { }
    }

    [RelayCommand]
    private void RemoveFrame(FileEntry? entry)
    {
        if (entry != null && !IsBusy) Frames.Remove(entry);
    }

    [RelayCommand]
    private void MoveFrameUp(FileEntry? entry) => Move(entry, -1);

    [RelayCommand]
    private void MoveFrameDown(FileEntry? entry) => Move(entry, 1);

    private void Move(FileEntry? entry, int delta)
    {
        if (entry == null || IsBusy) return;
        var from = Frames.IndexOf(entry);
        var to = from + delta;
        if (from < 0 || to < 0 || to >= Frames.Count) return;
        Frames.Move(from, to);
    }

    [RelayCommand]
    private void Clear()
    {
        if (!IsBusy) Frames.Clear();
        ErrorText = "";
    }

    private const double MeasureShare = 0.12;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (ResultPathFor == null || OpenResultAsync == null) return;
        IsBusy = true;
        IsCancelling = false;
        Progress = 0;
        DetailText = "";
        ErrorText = "";
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        try
        {
            var paths = StackFrameRange.WithoutResults(Frames.Select(f => f.FullPath).ToList());
            bool measure = AutoSelect && paths.Count >= 4;
            if (measure) paths = await PickSharpFramesAsync(paths, token);
            var resultPath = ResultPathFor(paths);
            var maxDimension = _settings.IsMobile ? _settings.WorkingMaxDimension : 8000;
            var options = new FocusStackOptions(maxDimension, (int)Strength, (int)Radius, Align);
            double from = measure ? MeasureShare : 0;
            var clock = Stopwatch.StartNew();
            var progress = new Progress<double>(p =>
            {
                if (token.IsCancellationRequested || !IsBusy) return;
                Progress = from + (1 - from) * p;
                StatusText = Loc.F("Stacking frames: {0} of {1}", Math.Min(paths.Count, (int)Math.Round(p * paths.Count)), paths.Count);
                DetailText = p > 0.03 ? Loc.F("About {0} left", Duration(clock.Elapsed.TotalSeconds / p * (1 - p))) : "";
            });
            StatusText = Loc.F("Stacking frames: {0} of {1}", 0, paths.Count);
            await FocusStackService.RenderAsync(paths, resultPath, options, progress, token);
            Progress = 1;
            Frames.Clear();
            _settings.TopModeSelection = 0;
            await OpenResultAsync(resultPath);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppLogger.LogError("Focus stacking failed", ex);
            ErrorText = ErrorDescription.Of(ex);
        }
        finally
        {
            IsBusy = false;
            IsCancelling = false;
            StatusText = "";
            DetailText = "";
            Progress = 0;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private static string Duration(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(1, seconds));
        return t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}:{t.Seconds:00}" : $"{t.Seconds} s";
    }

    private async Task<List<string>> PickSharpFramesAsync(List<string> paths, CancellationToken token)
    {
        StatusText = Loc.F("Measuring sharpness: {0} of {1}", 0, paths.Count);
        int done = 0;
        var scores = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        await QualityRanker.ScoreAsync(paths, (path, score) =>
        {
            if (score != null) scores[path] = score.Sharpness;
            int n = Interlocked.Increment(ref done);
            Dispatcher.UIThread.Post(() =>
            {
                if (token.IsCancellationRequested) return;
                Progress = MeasureShare * n / paths.Count;
                StatusText = Loc.F("Measuring sharpness: {0} of {1}", n, paths.Count);
            });
        }, token);
        var measured = paths.Select(p => scores.TryGetValue(p, out var v) ? (int?)v : null).ToList();
        if (measured.All(v => v == null)) return paths;
        var (from, to) = StackFrameRange.Auto(measured, 1, paths.Count, KeepPercent / 100);
        return to - from + 1 >= 2 ? paths.GetRange(from - 1, to - from + 1) : paths;
    }
}