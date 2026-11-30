using Microsoft.ML.OnnxRuntime;

namespace PhSpectre.Denoise;

public static class OrtOptions
{
    public static SessionOptions DirectML(int device, bool acceleratorOnly)
    {
        var options = new SessionOptions { EnableMemoryPattern = false, ExecutionMode = ExecutionMode.ORT_SEQUENTIAL };
        try
        {
            options.AppendExecutionProvider_DML(device);
            if (acceleratorOnly) RefuseCpu(options);
            return options;
        }
        catch
        {
            options.Dispose();
            throw;
        }
    }

    public static void RefuseCpu(SessionOptions options) =>
        options.AddSessionConfigEntry("session.disable_cpu_ep_fallback", "1");
}
