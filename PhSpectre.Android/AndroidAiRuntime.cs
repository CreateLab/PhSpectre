using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Android.Content;
using Android.OS;
using Microsoft.ML.OnnxRuntime;
using PhSpectre.Avalonia.Services;
using PhSpectre.Denoise;
using PhSpectre.Rendering;
using PhSpectre.Skin;
using PhSpectre.Subject;
using Environment = System.Environment;

namespace PhSpectre.Android;

internal static class AndroidAiRuntime
{
    private const int GpuDevice = 3, AcceleratorDevice = 4;

    public static void Register(Context context)
    {
        string maker = OperatingSystem.IsAndroidVersionAtLeast(31) ? Build.SocManufacturer ?? "" : Build.Hardware ?? "";
        bool qualcomm = maker is "QTI" or "Qualcomm" or "qcom" && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
        NativeLibrary.SetDllImportResolver(typeof(InferenceSession).Assembly, (library, assembly, path) =>
            library.Contains("onnxruntime") && !library.Contains("extensions")
                ? NativeLibrary.Load(qualcomm ? "libonnxruntime_qnn.so" : "libonnxruntime_std.so", assembly, path)
                : IntPtr.Zero);

        OnnxSkinSegmenter.Register(ex => AppLogger.LogError("Skin model failed", ex), qualcomm ? () => Qualcomm(false) : null);
        OnnxSubjectSegmenter.Register(ex => AppLogger.LogError("Subject model failed", ex));

        long version = context.PackageManager!.GetPackageInfo(context.PackageName!, 0)!.LongVersionCode;
        var engine = new OnnxDenoiseEngine($"{version}|{(qualcomm ? "qnn" : "nnapi")}|{Build.Fingerprint}", () => Model(context),
            _ => qualcomm ? Qualcomm(true) : NeuralNetworks());
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhSpectre");
        AiDenoiser.Current = new AiDenoiser(engine, Path.Combine(folder, "ai-denoise.txt"),
            ex => AppLogger.LogError("AI denoiser failed", ex));

        var slow = new OnnxDenoiseEngine($"{version}|cpu|{Build.Fingerprint}", () => Model(context), _ => new SessionOptions())
        {
            NeedsAccelerator = false,
        };
        AiDenoiser.Fallback = new AiDenoiseFallback(
            new AiDenoiser(slow, Path.Combine(folder, "ai-denoise-cpu.txt"), ex => AppLogger.LogError("AI denoiser (CPU) failed", ex)),
            Path.Combine(folder, "ai-denoise-cpu-accepted.txt"));
    }

    private static byte[] Model(Context context)
    {
        using var stream = context.Assets!.Open("denoiser.onnx");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static SessionOptions Qualcomm(bool acceleratorOnly)
    {
        var options = new SessionOptions();
        options.AppendExecutionProvider("QNN", new() { ["backend_path"] = "libQnnGpu.so" });
        if (acceleratorOnly) OrtOptions.RefuseCpu(options);
        return options;
    }

    private static SessionOptions NeuralNetworks()
    {
        // NNAPI also accepts a phone that only has its CPU reference device, ten times slower than ONNX Runtime itself.
        if (!HasAccelerator()) throw new NotSupportedException("NNAPI has no GPU or accelerator: " + Devices());
        var options = new SessionOptions();
        options.AppendExecutionProvider_Nnapi(NnapiFlags.NNAPI_FLAG_CPU_DISABLED | NnapiFlags.NNAPI_FLAG_USE_FP16);
        OrtOptions.RefuseCpu(options);
        return options;
    }

    private static bool HasAccelerator()
    {
        if (ANeuralNetworks_getDeviceCount(out uint count) != 0) return false;
        for (uint i = 0; i < count; i++)
            if (ANeuralNetworks_getDevice(i, out var device) == 0 && ANeuralNetworksDevice_getType(device, out int type) == 0
                && type is GpuDevice or AcceleratorDevice)
                return true;
        return false;
    }

    private static string Devices()
    {
        try
        {
            if (ANeuralNetworks_getDeviceCount(out uint count) != 0) return "device list unavailable";
            var names = new List<string>();
            for (uint i = 0; i < count; i++)
            {
                if (ANeuralNetworks_getDevice(i, out var device) != 0) continue;
                string name = ANeuralNetworksDevice_getName(device, out var text) == 0 ? Marshal.PtrToStringUTF8(text) ?? "?" : "?";
                names.Add(ANeuralNetworksDevice_getType(device, out int type) == 0 ? $"{name} ({type})" : name);
            }
            return names.Count == 0 ? "no devices" : string.Join(", ", names);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return "NNAPI missing";
        }
    }

    [DllImport("libneuralnetworks.so")] private static extern int ANeuralNetworksDevice_getName(IntPtr device, out IntPtr name);
    [DllImport("libneuralnetworks.so")] private static extern int ANeuralNetworks_getDeviceCount(out uint count);
    [DllImport("libneuralnetworks.so")] private static extern int ANeuralNetworks_getDevice(uint index, out IntPtr device);
    [DllImport("libneuralnetworks.so")] private static extern int ANeuralNetworksDevice_getType(IntPtr device, out int type);
}
