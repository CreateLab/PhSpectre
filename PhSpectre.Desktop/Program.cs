using System;
using Avalonia;
using PhSpectre.Avalonia;
using PhSpectre.Avalonia.Services;
using PhSpectre.Usb;
using PhSpectre.Wpd;
using PhSpectre.Heif;
using PhSpectre.Raw;
using PhSpectre.Services.Raw;

namespace PhSpectre.Desktop;

sealed class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        RawSupport.Register();
        LibRawSupport.TryRegister();
        HeifDesktopSupport.Register();

        DesktopAiRuntime.Register();

        PhSpectre.Mcp.McpHost.Register();

        CameraService.TransportFactory = OperatingSystem.IsWindows()
            ? WpdCameraFactory.OpenFirstFujifilmAsync
            : LibUsbCameraFactory.OpenFirstFujifilmAsync;

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}