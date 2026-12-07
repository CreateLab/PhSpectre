using PhSpectre.Localization;
using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using PhSpectre.Avalonia.Services;
using PhSpectre.Avalonia.ViewModels;

namespace PhSpectre.Avalonia.Views;

public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => WireViewModel();
        AttachedToVisualTree += (_, _) => { WireSafeArea(); WireBack(true); };
        DetachedFromVisualTree += (_, _) => WireBack(false);
    }

    private TopLevel? _backSource;

    private void WireBack(bool on)
    {
        if (_backSource != null) _backSource.BackRequested -= OnBackRequested;
        _backSource = on ? TopLevel.GetTopLevel(this) : null;
        if (_backSource != null) _backSource.BackRequested += OnBackRequested;
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.GoBack()) e.Handled = true;
    }

    private void WireSafeArea()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        var insets = topLevel?.InsetsManager;
        if (insets == null) return;

        ApplySafeArea(insets.SafeAreaPadding);
        insets.SafeAreaChanged += (_, e) => ApplySafeArea(e.SafeAreaPadding);
    }

    // On Android the window is already inside the system bars, and Avalonia reports the insets in px.
    private void ApplySafeArea(Thickness padding) =>
        RootPanel.Margin = OperatingSystem.IsAndroid() ? default : padding;

    private const double WideBreakpoint = 840;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        SizeSheet(e.NewSize.Height);
        if (DataContext is MainViewModel vm) vm.IsWide = e.NewSize.Width >= WideBreakpoint;
    }

    private const double CompactSheetHeight = 250;

    private void SizeSheet(double height) => SheetBorder.Height =
        DataContext is MainViewModel { Settings: { IsEditMode: true, Process.Masks.Compact: true } }
            ? CompactSheetHeight
            : Math.Clamp(height * 0.42, 300, 520);

    private void WireViewModel()
    {
        if (DataContext is not MainViewModel vm) return;
        vm.IsWide = Bounds.Width >= WideBreakpoint;
        vm.Settings.Process.Masks.PropertyChanged += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(MasksViewModel.Compact)) SizeSheet(Bounds.Height);
        };

        // Resolved per call: on Android there is no TopLevel yet when the DataContext is set.
        vm.PickImageAsync  = () => FileDialogService.PickImageAsync(RequireTopLevel());
        vm.PickImagesAsync = () => FileDialogService.PickImagesAsync(RequireTopLevel());
        vm.Settings.Stack.PickFramesAsync = async () =>
        {
            var picked = await FileDialogService.PickImagesAsync(RequireTopLevel(), Loc.T("Select focus stack frames"));
            var paths = new List<string>();
            foreach (var (stream, fileName) in picked)
            {
                var tempPath = PhotoTempFiles.New(fileName);
                await using (var fs = File.Create(tempPath))
                    await stream.CopyToAsync(fs);
                await stream.DisposeAsync();
                paths.Add(tempPath);
            }
            return paths;
        };
        vm.SavePngAsync    = (name, path) => FileDialogService.SavePngFromFileAsync(RequireTopLevel(), name, path);
        vm.Settings.OpenUrlAsync = url => RequireTopLevel().Launcher.LaunchUriAsync(new Uri(url));
    }

    private TopLevel RequireTopLevel() =>
        TopLevel.GetTopLevel(this) ?? throw new InvalidOperationException("MainView is not attached to a TopLevel.");
}
