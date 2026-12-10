using Android.App;
using Android.Content.Res;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using PhSpectre.Avalonia;
using PhSpectre.Avalonia.Services;
using PhSpectre.Services;
using PhSpectre.Services.Raw;
using PhSpectre.Raw;

namespace PhSpectre.Android
{
    [Application]
    public class Application : AvaloniaAndroidApplication<App>
    {
        protected Application(nint javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
        {
        }

        private long AvailableMemory()
        {
            var info = new ActivityManager.MemoryInfo();
            ((ActivityManager?)GetSystemService(ActivityService))?.GetMemoryInfo(info);
            return info.AvailMem;
        }

        protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        {
#if PLAY_STORE
            AppUpdateService.Enabled = false; // Play updates the app; no GitHub lookup
#endif
            RawSupport.Register();
            HeifImageFormat.Register(HeifBitmapDecoder.Instance);
            LibRawSupport.TryRegister(new LibRawOptions(Mobile: true, AvailableMemory: AvailableMemory));
            FileDialogService.GallerySaver = GallerySaver.SaveAsync;
            PhSpectre.Avalonia.Services.CameraService.TransportFactory = AndroidUsbCameraTransport.OpenFirstFujifilmAsync;
            ImageLoader.FastWorkingCopyDecoder = NativeImageDecoder.TryDecodeWorkingCopy;
            AndroidAiRuntime.Register(this);

            // Must run before base.CustomizeAppBuilder.
            var nightMode = Resources?.Configuration?.UiMode & UiMode.NightMask;
            App.PreferLightPalette = nightMode != UiMode.NightYes;

            return base.CustomizeAppBuilder(builder)
                .WithInterFont();
        }
    }
}