using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using PhSpectre.Masking;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Skin;

public sealed class OnnxSkinSegmenter : ISkinSegmenter
{
    private const int Size = 256, Classes = SegmentationResult.Classes;
    private const int Background = (int)PersonClass.Background, BodySkin = (int)PersonClass.BodySkin, FaceSkin = (int)PersonClass.FaceSkin;

    private readonly Action<Exception>? _onError;
    private readonly Func<SessionOptions>? _accelerator;
    private readonly object _gate = new();
    private InferenceSession? _session;
    private bool _loaded, _accelerated;

    public OnnxSkinSegmenter(Action<Exception>? onError = null, Func<SessionOptions>? accelerator = null)
    {
        _onError = onError;
        _accelerator = accelerator;
    }

    public static void Register(Action<Exception>? onError = null, Func<SessionOptions>? accelerator = null) =>
        SkinRetouch.Segmenter = new OnnxSkinSegmenter(onError, accelerator);

    private void Load(bool accelerate)
    {
        _loaded = true;
        try
        {
            using var stream = typeof(OnnxSkinSegmenter).Assembly.GetManifestResourceStream("selfie_multiclass.onnx")
                               ?? throw new InvalidOperationException("The skin model is missing from the program.");
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            var model = bytes.ToArray();
            // The Windows build can report usage events; nothing here may report anything.
            OrtEnv.Instance().DisableTelemetryEvents();
            if (accelerate && _accelerator != null)
            {
                try
                {
                    using var options = _accelerator();
                    _session = new InferenceSession(model, options);
                    _accelerated = true;
                    return;
                }
                catch (Exception ex) { _onError?.Invoke(ex); }
            }
            _session = OnProcessor(model);
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
        }
    }

    private static InferenceSession OnProcessor(byte[] model)
    {
        int threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        try
        {
            using var options = new SessionOptions { IntraOpNumThreads = 1 };
            options.AppendExecutionProvider("XNNPACK",
                new Dictionary<string, string> { ["intra_op_num_threads"] = threads.ToString() });
            return new InferenceSession(model, options);
        }
        catch (OnnxRuntimeException)
        {
            return new InferenceSession(model);
        }
    }

    private static void Shrink(Image<Rgb24> photo, Span<float> into)
    {
        const int samples = 4;
        var columns = new int[Size * samples];
        for (int i = 0; i < columns.Length; i++) columns[i] = (int)((i + 0.5) * photo.Width / columns.Length);
        var sum = new float[Size * 3];
        for (int y = 0; y < Size; y++)
        {
            Array.Clear(sum);
            for (int sy = 0; sy < samples; sy++)
            {
                int py = (int)((y * samples + sy + 0.5) * photo.Height / (Size * samples));
                var row = photo.Frames.RootFrame.DangerousGetPixelRowMemory(py).Span;
                for (int i = 0; i < columns.Length; i++)
                {
                    var p = row[columns[i]];
                    int o = i / samples * 3;
                    sum[o] += p.R; sum[o + 1] += p.G; sum[o + 2] += p.B;
                }
            }
            const float unit = 1f / (255f * samples * samples);
            for (int x = 0; x < Size * 3; x++) into[y * Size * 3 + x] = sum[x] * unit;
        }
    }

    public SkinMask? Segment(Image<Rgb24> photo)
    {
        ArgumentNullException.ThrowIfNull(photo);
        lock (_gate)
        {
            if (!_loaded) Load(accelerate: true);
            var mask = Run(photo);
            if (mask != null || !_accelerated) return mask;
            _session?.Dispose();
            _session = null;
            _accelerated = false;
            Load(accelerate: false);
            return Run(photo);
        }
    }

    private SkinMask? Run(Image<Rgb24> photo)
    {
        var session = _session;
        if (session == null) return null;
        try
        {
            var input = new DenseTensor<float>(new[] { 1, Size, Size, 3 });
            Shrink(photo, input.Buffer.Span);

            string name = session.InputMetadata.Keys.First();
            using var results = session.Run([NamedOnnxValue.CreateFromTensor(name, input)]);
            var logits = results.First().AsTensor<float>().ToArray();

            var skin = new float[Size * Size];
            var person = new float[Size * Size];
            var planes = Enumerable.Range(0, Classes).Select(_ => new float[Size * Size]).ToArray();
            Span<float> score = stackalloc float[Classes];
            for (int n = 0; n < skin.Length; n++)
            {
                float max = float.MinValue, sum = 0f;
                for (int c = 0; c < Classes; c++) max = Math.Max(max, logits[n * Classes + c]);
                for (int c = 0; c < Classes; c++) sum += score[c] = MathF.Exp(logits[n * Classes + c] - max);
                skin[n] = (score[BodySkin] + score[FaceSkin]) / sum;
                person[n] = 1f - score[Background] / sum;
                for (int c = 0; c < Classes; c++) planes[c][n] = score[c] / sum;
            }
            return new SkinMask(skin, Size, Size).WithPeople(person, photo).WithClasses(new SegmentationResult(planes, Size, Size));
        }
        catch (OnnxRuntimeException ex)
        {
            _onError?.Invoke(ex);
            return null;
        }
    }
}
