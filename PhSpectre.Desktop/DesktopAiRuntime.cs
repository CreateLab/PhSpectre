using System;
using System.IO;
using System.Reflection;
using Microsoft.ML.OnnxRuntime;
using PhSpectre.Avalonia.Services;
using PhSpectre.Denoise;
using PhSpectre.Rendering;
using PhSpectre.Skin;
using PhSpectre.Subject;

namespace PhSpectre.Desktop;

internal static class DesktopAiRuntime
{
    public static void Register()
    {
        bool windows = OperatingSystem.IsWindows();
        OnnxSkinSegmenter.Register(ex => AppLogger.LogError("Skin model failed", ex),
            windows ? () => OrtOptions.DirectML(0, acceleratorOnly: false) : null);
        OnnxSubjectSegmenter.Register(ex => AppLogger.LogError("Subject model failed", ex));

        string version = typeof(DesktopAiRuntime).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var engine = new OnnxDenoiseEngine($"{version}|{(windows ? "dml" : "cpu")}|{Environment.OSVersion.VersionString}", Model,
            windows ? device => OrtOptions.DirectML(device, acceleratorOnly: true) : _ => new SessionOptions())
        {
            Candidates = windows ? 2 : 1,
            NeedsAccelerator = windows,
            RemembersCheck = !windows,
        };
        AiDenoiser.Current = new AiDenoiser(engine,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhSpectre", "ai-denoise.txt"),
            ex => AppLogger.LogError("AI denoiser failed", ex));
    }

    private static byte[] Model()
    {
        using var stream = typeof(DesktopAiRuntime).Assembly.GetManifestResourceStream("denoiser.onnx")
                           ?? throw new InvalidOperationException("The denoiser model is missing from the program.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
