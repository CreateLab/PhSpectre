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
            if (DataContext is ProcessViewModel vm) await EditActions.ExportAllAsync(TopLevel.GetTopLevel(this), vm);
        };
        ExportButton.Click += async (_, _) =>
        {
            if (DataContext is ProcessViewModel vm) await EditActions.ExportAsync(TopLevel.GetTopLevel(this), vm);
        };
    }
}
