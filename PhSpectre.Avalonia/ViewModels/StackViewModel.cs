using PhSpectre.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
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

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (ResultPathFor == null || OpenResultAsync == null) return;
        IsBusy = true;
        ErrorText = "";
        try
        {
            var paths = Frames.Select(f => f.FullPath).ToList();
            var resultPath = ResultPathFor(paths);
            var maxDimension = _settings.IsMobile ? _settings.WorkingMaxDimension : 32768;
            await FocusStackService.RenderAsync(paths, resultPath, new FocusStackOptions(maxDimension), null, CancellationToken.None);
            Frames.Clear();
            _settings.TopModeSelection = 0;
            await OpenResultAsync(resultPath);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("Focus stacking failed", ex);
            ErrorText = ErrorDescription.Of(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
