# Third-party notices

PhSpectre uses the following open-source components. Each is used under its own license; please see the respective project for the full license text.

| Component | License | Project |
|---|---|---|
| Avalonia (UI framework, Fluent theme, Android host) | MIT | https://github.com/AvaloniaUI/Avalonia |
| Avalonia.Fonts.Inter / Inter typeface | SIL Open Font License 1.1 | https://rsms.me/inter/ |
| JetBrains Mono typeface | SIL Open Font License 1.1 | https://github.com/JetBrains/JetBrainsMono |
| SkiaSharp / HarfBuzzSharp | MIT | https://github.com/mono/SkiaSharp |
| CommunityToolkit.Mvvm | MIT | https://github.com/CommunityToolkit/dotnet |
| Material.Icons.Avalonia | MIT | https://github.com/SKProCH/Material.Icons |
| Net.Codecrete.QrCodeGenerator | MIT | https://github.com/manuelbl/QrCodeGenerator |
| Xamarin.AndroidX.* (Android bindings) | MIT / Apache-2.0 | https://github.com/xamarin/AndroidX |
| ONNX Runtime (runs the skin, subject and denoiser models; QNN build on Android) | MIT | https://github.com/microsoft/onnxruntime |
| DirectML (Windows) | Microsoft Software License Terms | https://www.nuget.org/packages/Microsoft.AI.DirectML |
| Qualcomm AI Engine Direct runtime, GPU libraries (Android) | Qualcomm AI Stack License; license and notices are inside the APK under `assets/licenses/qualcomm` | https://softwarecenter.qualcomm.com |
| MediaPipe Selfie Multiclass 256x256 (skin model, converted to ONNX) | Apache-2.0 | https://ai.google.dev/edge/mediapipe/solutions/vision/image_segmenter |
| U²-Net-p (subject model, ONNX export from the rembg project) | Apache-2.0 | https://github.com/xuebinqin/U-2-Net |
| SixLabors.ImageSharp, ImageSharp.Drawing | Six Labors Split License (Apache-2.0 for qualifying open-source use) | https://sixlabors.com/products/imagesharp/ |
| LibRaw 0.22.3 (develops RAW sensor data; built from source into `phraw`, dynamically linked, no GPL demosaic packs) | CDDL-1.0 (dual-licensed with LGPL-2.1; CDDL chosen) | https://www.libraw.org |
| Lensfun lens database (distortion and vignetting profiles for Canon, Nikon, Sigma, Sony, Tamron, Fujifilm and Viltrox lenses, cut down by `scripts/gen-lens-profiles.mjs`; the data is a derived work and stays under the same terms, the library is not used) | CC BY-SA 3.0 | https://lensfun.github.io |
| Microsoft Visual C++ OpenMP runtime `vcomp140.dll` (Windows, next to `phraw.dll`) | Microsoft Visual C++ redistributable terms | https://learn.microsoft.com/cpp/windows/redistributing-visual-cpp-files |

## Bundled content

- **Looks** (`PhSpectre.Avalonia/Assets/Looks`): the 28 presets and 60 LUTs shipped with the app.
- **Community film recipes** (`PhSpectre.Avalonia/Assets/Recipes/library.json`): camera settings only (no images), each credited to its author with a link to the source inside the app.

Fujifilm and film simulation names are trademarks of their respective owners; PhSpectre is not affiliated with them.
