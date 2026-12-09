---
name: phspectre-android-device-test
description: Install and check a PhSpectre build on a real Android phone or tablet without touching the installed app. Use for device acceptance, Android-only UI bugs, phone-size emulation, or Release build problems.
---

# Android device testing

## Side-by-side install

Build with another application id so the installed Play/GitHub build and its data stay untouched:

`dotnet publish PhSpectre.Android -c Release -p:ApplicationId=com.createlab.phspectre.dev`

Real package: `com.createlab.phspectre` (never change it). adb: `C:\Android\sdk\platform-tools`. For CLI Android builds pass `-p:JavaSdkDirectory=C:\Android\jdk` (JAVA_HOME is a placeholder).
Connect one device at a time.

## Traps

- After temporary source patches delete `PhSpectre.Android/obj/Release`, otherwise the APK crashes at start ("Compressed assembly ... is larger").
- A Release build was once killed for lack of RAM: close other heavy programs.
- `MenuFlyout` does not appear on Android; a `Flyout` with buttons does.
- Drive UI with real taps on the device. Calling view models from a harness hides Android-only problems.
- Mono on Android: `AdvSimd` reports unsupported, `Vector128.Shuffle` is slower than scalar.
- A `libonnxruntime.so` file in the package makes .NET Android load it and skip the DllImport resolver (denoise/skin libraries).
- NNAPI listing only `nnapi-reference` means CPU: the AI denoiser must not count that as an accelerator.

## Phone size on the tablet (portrait only)

```
adb shell wm size 1080x2640
adb shell wm density 480
adb shell wm set-ignore-orientation-request true
```
Reset all three afterwards (`wm size reset`, `wm density reset`, `wm set-ignore-orientation-request false`). Phone landscape is out of scope.

## Package check

`scripts/check-android-package.ps1` verifies the native libraries are in the package.
