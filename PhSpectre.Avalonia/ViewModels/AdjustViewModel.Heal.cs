using System;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using PhSpectre.Rendering;

namespace PhSpectre.Avalonia.ViewModels;

public sealed partial class AdjustViewModel
{
    public int SpotCount => Value.Spots?.Items.Length ?? 0;
    public bool HasSpots => SpotCount > 0;

    public void AddSpot(HealSpot spot) => Apply(Value with { Spots = new HealSet([.. Value.Spots?.Items ?? [], spot]) });

    [RelayCommand]
    private void UndoSpot()
    {
        var items = Value.Spots?.Items ?? [];
        if (items.Length == 0) return;
        Apply(Value with { Spots = items.Length > 1 ? new HealSet(items[..^1]) : null });
    }

    [RelayCommand]
    private void ClearSpots() => Apply(Value with { Spots = null });
}
