using PhSpectre.Localization;
using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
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

    private const double CompactSheetHeight = 250, SmallestSheet = 220, LargestSheetShare = 0.75;

    private (double Pointer, double Height)? _grip;

    private void SizeSheet(double height) => SheetBorder.Height = DataContext switch
    {
        MainViewModel { Settings: { IsEditMode: true, Process.Masks.Compact: true } } => CompactSheetHeight,
        MainViewModel { Settings.SheetShare: > 0 and var share } => SheetHeight(height, height * share),
        _ => Math.Clamp(height * 0.42, 300, 520),
    };

    private static double SheetHeight(double view, double wanted) =>
        Math.Clamp(wanted, SmallestSheet, Math.Max(SmallestSheet, view * LargestSheetShare));

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainViewModel { Settings: { IsEditMode: true, Process.Masks.Compact: true } }) return;
        _grip = (e.GetPosition(this).Y, SheetBorder.Height);
        e.Pointer.Capture((IInputElement?)sender);
        e.PreventGestureRecognition();
        e.Handled = true;
    }

    private void OnGripMoved(object? sender, PointerEventArgs e)
    {
        if (_grip is not { } grip) return;
        SheetBorder.Height = SheetHeight(Bounds.Height, grip.Height + grip.Pointer - e.GetPosition(this).Y);
        e.Handled = true;
    }

    private void OnGripReleased(object? sender, PointerReleasedEventArgs e)
    {
        KeepSheetHeight();
        e.Pointer.Capture(null);
    }

    private void OnGripLost(object? sender, PointerCaptureLostEventArgs e) => KeepSheetHeight();

    private void KeepSheetHeight()
    {
        if (_grip is not { } grip) return;
        _grip = null;
        if (DataContext is MainViewModel vm && Bounds.Height > 0 && SheetBorder.Height != grip.Height)
            vm.Settings.SheetShare = SheetBorder.Height / Bounds.Height;
    }

    private void WireViewModel()
    {
        if (DataContext is not MainViewModel vm) return;
        vm.IsWide = Bounds.Width >= WideBreakpoint;
        vm.Settings.Process.Masks.PropertyChanged += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(MasksViewModel.Compact)) SizeSheet(Bounds.Height);
        };

        // Resolved per call: on Android there is no TopLevel yet when the DataContext is set.
        vm.PickPhotosAsync = () => FileDialogService.PickImagesAsync(RequireTopLevel(), Loc.T("Open photos"));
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
