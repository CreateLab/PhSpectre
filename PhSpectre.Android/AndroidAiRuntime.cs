using System;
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
        AiDenoiser.Current = new AiDenoiser(engine,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhSpectre", "ai-denoise.txt"),
            ex => AppLogger.LogError("AI denoiser failed", ex));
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
        if (!HasAccelerator()) throw new NotSupportedException("NNAPI has no GPU or accelerator on this device.");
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

    [DllImport("libneuralnetworks.so")] private static extern int ANeuralNetworks_getDeviceCount(out uint count);
    [DllImport("libneuralnetworks.so")] private static extern int ANeuralNetworks_getDevice(uint index, out IntPtr device);
    [DllImport("libneuralnetworks.so")] private static extern int ANeuralNetworksDevice_getType(IntPtr device, out int type);
}
