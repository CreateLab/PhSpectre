using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Avalonia.Models;
using PhSpectre.Avalonia.Services;
using PhSpectre.Localization;

namespace PhSpectre.Avalonia.ViewModels;

public partial class MainWindowViewModel
{
    private CancellationTokenSource? _rankCts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QualityButtonText))]
    private bool _isRanking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QualityButtonText))]
    private bool _isQualityOrder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QualityButtonText))]
    private int _rankedCount;

    public bool CanRank => Files.Count > 1;

    public string QualityButtonText =>
        IsRanking ? Loc.F("Cancel ({0}/{1})", RankedCount, Files.Count)
        : IsQualityOrder ? Loc.T("Sort by name")
        : Loc.T("Rank by quality");

    [RelayCommand]
    private void ToggleQualityOrder()
    {
        if (IsRanking) { _rankCts?.Cancel(); return; }
        if (IsQualityOrder) { SortByName(); return; }
        _ = RankByQualityAsync();
    }

    public async Task<bool> RankByQualityAsync()
    {
        if (IsRanking || Files.Count == 0) return false;
        _rankCts?.Cancel();
        var cts = _rankCts = new CancellationTokenSource();
        var files = Files.ToList();
        var byPath = files.ToDictionary(f => f.FullPath);
        RankedCount = files.Count(f => f.Quality != null);
        IsRanking = true;
        try
        {
            var pending = files.Where(f => f.Quality == null).Select(f => f.FullPath).ToList();
            await QualityRanker.ScoreAsync(pending, (path, score) => Dispatcher.UIThread.Post(() =>
            {
                if (score == null) return;
                byPath[path].Quality = score;
                RankedCount++;
            }), cts.Token);
            await Dispatcher.UIThread.InvokeAsync(() => { });
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            IsRanking = false;
        }

        Reorder(Files.OrderByDescending(f => f.Quality?.Total ?? -1).ThenBy(f => f.FileName, StringComparer.OrdinalIgnoreCase));
        IsQualityOrder = true;
        return true;
    }

    public void SortByName()
    {
        Reorder(Files.OrderBy(f => f.FullPath, StringComparer.Ordinal));
        IsQualityOrder = false;
    }

    private void Reorder(IEnumerable<FileEntry> order)
    {
        var ordered = order.ToList();
        var selected = SelectedFile;
        for (int i = 0; i < ordered.Count; i++)
        {
            int from = Files.IndexOf(ordered[i]);
            if (from != i) Files.Move(from, i);
        }
        if (selected != null && !ReferenceEquals(SelectedFile, selected)) SelectedFile = selected;
    }

    private void ResetQuality()
    {
        _rankCts?.Cancel();
        IsRanking = false;
        IsQualityOrder = false;
        RankedCount = 0;
    }
}
