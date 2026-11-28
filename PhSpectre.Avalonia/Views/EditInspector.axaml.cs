using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Interactivity;
using PhSpectre.Avalonia.ViewModels;

namespace PhSpectre.Avalonia.Views;

public partial class EditInspector : UserControl
{
    public static readonly StyledProperty<bool> RailProperty = AvaloniaProperty.Register<EditInspector, bool>(nameof(Rail), true);
    public bool Rail { get => GetValue(RailProperty); set => SetValue(RailProperty, value); }

    private async void SaveLookFile_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: GradeItemViewModel item })
            await EditActions.SaveLookAsync(TopLevel.GetTopLevel(this), item.Owner, item);
    }

    public EditInspector()
    {
        InitializeComponent();
        ImportButton.Click += async (_, _) =>
        {
            if (DataContext is ProcessViewModel vm) await EditActions.ImportAsync(TopLevel.GetTopLevel(this), vm);
        };
        ExportAllButton.Click += async (_, _) =>
        {
            if (DataContext is not ProcessViewModel vm) return;
            if (vm.Settings.FrameIsCardType) { if (vm.Settings.CardSaveAllCommand?.CanExecute(null) == true) vm.Settings.CardSaveAllCommand.Execute(null); }
            else await EditActions.ExportAllAsync(TopLevel.GetTopLevel(this), vm);
        };
        ExportButton.Click += async (_, _) =>
        {
            if (DataContext is not ProcessViewModel vm) return;
            if (vm.Settings.FrameIsCardType) { if (vm.Settings.CardSaveCommand?.CanExecute(null) == true) vm.Settings.CardSaveCommand.Execute(null); }
            else await EditActions.ExportAsync(TopLevel.GetTopLevel(this), vm);
        };
    }
}
