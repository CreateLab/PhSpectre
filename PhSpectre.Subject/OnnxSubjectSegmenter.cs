using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using PhSpectre.Masking;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Subject;

public sealed class OnnxSubjectSegmenter : ISubjectSegmenter
{
    private const int Size = 320, Samples = 4;
    // The model's own highest answer; below it there is no clear subject, and stretching would invent one.
    private const float LeastConfidence = 0.5f;
    private static readonly float[] Mean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] Deviation = [0.229f, 0.224f, 0.225f];

    private readonly Func<byte[]?> _model;
    private readonly Action<Exception>? _onError;
    private readonly object _gate = new();
    private InferenceSession? _session;
    private bool _loaded;

    public OnnxSubjectSegmenter(Action<Exception>? onError = null, Func<byte[]?>? model = null)
    {
        _onError = onError;
        _model = model ?? Bundled;
    }

    public static void Register(Action<Exception>? onError = null) => SubjectSegmentation.Current = new OnnxSubjectSegmenter(onError);

    private static byte[]? Bundled()
    {
        using var stream = typeof(OnnxSubjectSegmenter).Assembly.GetManifestResourceStream("u2netp.onnx");
        if (stream == null) return null;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private void Load()
    {
        _loaded = true;
        try
        {
            if (_model() is not { } model)
            {
                _onError?.Invoke(new InvalidOperationException("The subject model is missing from the program."));
                return;
            }
            // The Windows build can report usage events; nothing here may report anything.
            OrtEnv.Instance().DisableTelemetryEvents();
            _session = OnProcessor(model);
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
        }
    }

    // No XNNPACK: with this model it aborts the whole process on Android.
    private static InferenceSession OnProcessor(byte[] model)
    {
        using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };
        return new InferenceSession(model, options);
    }

    public SubjectMap? Segment(Image<Rgb24> photo)
    {
        ArgumentNullException.ThrowIfNull(photo);
        lock (_gate)
        {
            if (!_loaded) Load();
            if (_session is not { } session) return null;
            try
            {
                var input = new DenseTensor<float>(new[] { 1, 3, Size, Size });
                Fill(photo, input.Buffer.Span);
                using var results = session.Run([NamedOnnxValue.CreateFromTensor(session.InputMetadata.Keys.First(), input)]);
                return new SubjectMap(Stretch(results.First().AsTensor<float>().ToArray()), Size, Size);
            }
            catch (OnnxRuntimeException ex)
            {
                _onError?.Invoke(ex);
                return null;
            }
        }
    }

    internal static float[] Stretch(float[] values)
    {
        float low = float.MaxValue, high = float.MinValue;
        foreach (var v in values)
        {
            low = Math.Min(low, v);
            high = Math.Max(high, v);
        }
        if (!(high >= LeastConfidence)) return new float[values.Length];
        float scale = 1f / Math.Max(high - low, 1e-6f);
        for (int i = 0; i < values.Length; i++) values[i] = (values[i] - low) * scale;
        return values;
    }

    private static void Fill(Image<Rgb24> photo, Span<float> into)
    {
        var columns = new int[Size * Samples];
        for (int i = 0; i < columns.Length; i++) columns[i] = (int)((i + 0.5) * photo.Width / columns.Length);
        var sum = new float[Size * 3];
        var pixels = new float[Size * Size * 3];
        float brightest = 1e-6f;
        for (int y = 0; y < Size; y++)
        {
            Array.Clear(sum);
            for (int sy = 0; sy < Samples; sy++)
            {
                int py = (int)((y * Samples + sy + 0.5) * photo.Height / (Size * Samples));
                var row = photo.Frames.RootFrame.DangerousGetPixelRowMemory(py).Span;
                for (int i = 0; i < columns.Length; i++)
                {
                    var p = row[columns[i]];
                    int o = i / Samples * 3;
                    sum[o] += p.R; sum[o + 1] += p.G; sum[o + 2] += p.B;
                }
            }
            for (int i = 0; i < sum.Length; i++)
            {
                float v = sum[i] / (Samples * Samples);
                pixels[y * Size * 3 + i] = v;
                brightest = Math.Max(brightest, v);
            }
        }
        // The published preprocessing divides by the brightest value of the picture, not by 255.
        for (int i = 0; i < Size * Size; i++)
        for (int c = 0; c < 3; c++)
            into[c * Size * Size + i] = (pixels[i * 3 + c] / brightest - Mean[c]) / Deviation[c];
    }
}
