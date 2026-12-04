using PhSpectre.Localization;
using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using PhSpectre.Avalonia.Services;
using PhSpectre.Avalonia.ViewModels;
using PhSpectre.Avalonia.Views;

namespace PhSpectre.Avalonia;

public partial class App : Application
{
    public static bool PreferLightPalette;

    public override void Initialize()
    {
        // Before any XAML or view model reads a string.
        Loc.Use(SettingsStorage.Load().Language);
        PhSpectre.Masking.MaskSetConverter.Skipped = message => AppLogger.LogError(message);
        AvaloniaXamlLoader.Load(this);
        Views.SliderTapToSeek.Register();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            ApplyColorScheme(SettingsStorage.Load().ColorScheme);

            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                AppLogger.LogError("Unhandled exception", e.ExceptionObject as Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                AppLogger.LogError("Unobserved task exception", e.Exception);
                e.SetObserved();
            };

            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainWindowViewModel()
            };
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime singleViewFactoryApplicationLifetime)
        {
            ApplyColorScheme(SettingsStorage.Load().ColorScheme);

            singleViewFactoryApplicationLifetime.MainViewFactory =
                () => new MainView { DataContext = new MainViewModel() };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            ApplyColorScheme(SettingsStorage.Load().ColorScheme);

            singleViewPlatform.MainView = new MainView
            {
                DataContext = new MainViewModel()
            };
        }

        base.OnFrameworkInitializationCompleted();

        _ = AppUpdateService.Instance.CheckAsync();
    }

    public static void ApplyColorScheme(AppColorScheme appearance)
    {
        if (Current is not { } app) return;
        app.RequestedThemeVariant = appearance switch
        {
            AppColorScheme.Light => ThemeVariant.Light,
            AppColorScheme.Dark => ThemeVariant.Dark,
            _ => OperatingSystem.IsAndroid()
                ? (PreferLightPalette ? ThemeVariant.Light : ThemeVariant.Dark)
                : ThemeVariant.Default
        };
    }
}
