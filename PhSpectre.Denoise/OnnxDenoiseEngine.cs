using Microsoft.ML.OnnxRuntime;
using PhSpectre.Rendering;

namespace PhSpectre.Denoise;

public sealed class OnnxDenoiseEngine(string key, Func<byte[]> model, Func<int, SessionOptions> options) : IAiDenoiseEngine
{
    public const string ModelVersion = "denoiser-1";

    public string Key => $"{ModelVersion}|{key}";
    public int Candidates { get; init; } = 1;
    public bool NeedsAccelerator { get; init; } = true;
    public bool RemembersCheck { get; init; } = true;

    public IAiTileBackend Open(int candidate)
    {
        // The Windows build can report usage events; nothing here may report anything.
        OrtEnv.Instance().DisableTelemetryEvents();
        using var chosen = options(candidate);
        return new Backend(new InferenceSession(model(), chosen));
    }

    private sealed class Backend(InferenceSession session) : IAiTileBackend
    {
        private static readonly long[] Shape = [1, 3, AiDenoiser.TileSize, AiDenoiser.TileSize];
        private static readonly string[] Inputs = ["image"], Outputs = ["output"];

        public void Run(float[] input, float[] output)
        {
            using var run = new RunOptions();
            using var from = OrtValue.CreateTensorValueFromMemory(input, Shape);
            using var to = OrtValue.CreateTensorValueFromMemory(output, Shape);
            session.Run(run, Inputs, [from], Outputs, [to]);
        }

        public void Dispose() => session.Dispose();
    }
}
