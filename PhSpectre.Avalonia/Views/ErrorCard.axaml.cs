using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace PhSpectre.Avalonia.Views;

public partial class ErrorCard : UserControl
{
    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<ErrorCard, string?>(nameof(Message));

    // What "Copy details" puts on the clipboard; the message itself when empty.
    public static readonly StyledProperty<string?> DetailsProperty =
        AvaloniaProperty.Register<ErrorCard, string?>(nameof(Details));

    public string? Details
    {
        get => GetValue(DetailsProperty);
        set => SetValue(DetailsProperty, value);
    }

    public static readonly StyledProperty<ICommand?> TryAgainCommandProperty =
        AvaloniaProperty.Register<ErrorCard, ICommand?>(nameof(TryAgainCommand));

    public static readonly StyledProperty<ICommand?> DismissCommandProperty =
        AvaloniaProperty.Register<ErrorCard, ICommand?>(nameof(DismissCommand));

    public ICommand? DismissCommand
    {
        get => GetValue(DismissCommandProperty);
        set => SetValue(DismissCommandProperty, value);
    }

    public string? Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public ICommand? TryAgainCommand
    {
        get => GetValue(TryAgainCommandProperty);
        set => SetValue(TryAgainCommandProperty, value);
    }

    public ErrorCard()
    {
        InitializeComponent();
    }

    private async void CopyDetails_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        // Errors set as plain text (a failed save) carry no details of their own.
        var text = !string.IsNullOrEmpty(Details) ? Details : Message;
        if (clipboard != null && !string.IsNullOrEmpty(text))
            await clipboard.SetTextAsync(text);
    }
}
