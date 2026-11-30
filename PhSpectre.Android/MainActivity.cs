using System;
using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Avalonia.Android;
using PhSpectre.Avalonia.Services;

#if !PLAY_STORE
[assembly: global::Android.App.UsesPermission(global::Android.Manifest.Permission.Internet)]
#endif

namespace PhSpectre.Android;

[Activity(
    Label = "PhSpectre",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@mipmap/ic_launcher",
    RoundIcon = "@mipmap/ic_launcher_round",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        ScreenAwake.Request = () =>
        {
            RunOnUiThread(() => Window?.AddFlags(WindowManagerFlags.KeepScreenOn));
            return new Release(() => RunOnUiThread(() => Window?.ClearFlags(WindowManagerFlags.KeepScreenOn)));
        };
    }

    private sealed class Release(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}