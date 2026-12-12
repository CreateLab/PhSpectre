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

    private SettingsViewModel? _settings;

    public override void OnFrameworkInitializationCompleted()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AppLogger.LogError("Unhandled exception", e.ExceptionObject as Exception);
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLogger.LogError("Unobserved task exception", e.Exception);
            e.SetObserved();
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            ApplyColorScheme(SettingsStorage.Load().ColorScheme);

            var vm = new MainWindowViewModel();
            _settings = vm.Settings;
            desktop.MainWindow = new MainWindow { DataContext = vm };
            desktop.Exit += (_, _) => _settings?.CommitPendingEdit();
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime singleViewFactoryApplicationLifetime)
        {
            ApplyColorScheme(SettingsStorage.Load().ColorScheme);

            singleViewFactoryApplicationLifetime.MainViewFactory = () =>
            {
                var vm = new MainViewModel();
                _settings = vm.Settings;
                return new MainView { DataContext = vm };
            };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            ApplyColorScheme(SettingsStorage.Load().ColorScheme);

            var vm = new MainViewModel();
            _settings = vm.Settings;
            singleViewPlatform.MainView = new MainView { DataContext = vm };
        }
        // Android may kill the app in the background, so the last half second of slider work is saved when it leaves.
        if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
            activatable.Deactivated += (_, _) => _settings?.CommitPendingEdit();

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
