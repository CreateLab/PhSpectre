using Avalonia;
using Avalonia.Controls;

namespace PhSpectre.Avalonia.Views;

public partial class StackModeView : UserControl
{
    private const double NarrowWidth = 760;
    private bool? _narrow;

    public StackModeView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width < NarrowWidth);
    }

    private void Arrange(bool narrow)
    {
        if (_narrow == narrow) return;
        _narrow = narrow;
        var side = this.FindControl<Border>("SidePanel")!;
        var root = this.FindControl<Grid>("Root")!;
        root.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "*,344");
        root.RowDefinitions = new RowDefinitions(narrow ? "*,Auto" : "*");
        Grid.SetColumn(side, narrow ? 0 : 1);
        Grid.SetRow(side, narrow ? 1 : 0);
        side.MaxHeight = narrow ? 300 : double.PositiveInfinity;
        side.BorderThickness = narrow ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);
    }
}
