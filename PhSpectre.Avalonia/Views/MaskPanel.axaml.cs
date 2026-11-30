using System;
using global::Avalonia.Controls;
using global::Avalonia.Layout;
using PhSpectre.Avalonia.ViewModels;
using PhSpectre.Localization;
using PhSpectre.Masking;

namespace PhSpectre.Avalonia.Views;

public partial class MaskPanel : UserControl
{
    public MaskPanel()
    {
        InitializeComponent();
        Offer(AddMask, (vm, kind) => vm.AddMask(kind));
        Offer(AddPart, (vm, kind) => vm.AddComponent(kind, MaskOp.Add));
        Offer(SubtractPart, (vm, kind) => vm.AddComponent(kind, MaskOp.Subtract));
        Offer(IntersectPart, (vm, kind) => vm.AddComponent(kind, MaskOp.Intersect));
    }

    // MenuFlyout does not show up on Android.
    private void Offer(Button button, Action<MasksViewModel, MaskKind> choose)
    {
        var list = new StackPanel { MinWidth = 220, Spacing = 4 };
        var flyout = new Flyout { Content = list, Placement = PlacementMode.BottomEdgeAlignedRight };
        flyout.Opening += (_, _) =>
        {
            list.Children.Clear();
            foreach (var kind in Enum.GetValues<MaskKind>())
            {
                bool available = MasksViewModel.IsAvailable(kind);
                var name = MasksViewModel.NameOf(kind);
                var item = new Button
                {
                    Content = available ? name : Loc.F("{0} (model not available)", name), IsEnabled = available,
                    MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Center, Classes = { "secondary" }
                };
                item.Click += (_, _) =>
                {
                    flyout.Hide();
                    if (DataContext is MasksViewModel vm) choose(vm, kind);
                };
                list.Children.Add(item);
            }
        };
        button.Flyout = flyout;
    }
}
