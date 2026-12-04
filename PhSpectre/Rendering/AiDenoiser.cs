using System.Diagnostics;
using System.Globalization;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Rendering;

public interface IAiTileBackend : IDisposable
{
    void Run(float[] input, float[] output);
}

public interface IAiDenoiseEngine
{
    string Key { get; }
    int Candidates { get; }
    bool NeedsAccelerator { get; }
    bool RemembersCheck { get; }
    IAiTileBackend Open(int candidate);
}

public enum AiDenoiseState { Unknown, Available, Unavailable }

public sealed class AiDenoiseFallback(AiDenoiser denoiser, string acceptedFile)
{
    public AiDenoiser Denoiser => denoiser;

    public bool Accepted => File.Exists(acceptedFile);

    public void Accept()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(acceptedFile))!);
        File.WriteAllText(acceptedFile, "1");
    }
}

public sealed class AiDenoiseException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class AiTileCache(int capacity = 24)
{
    private readonly Dictionary<(int, int), LinkedListNode<((int, int) At, float[] Values)>> _tiles = new();
    private readonly LinkedList<((int, int) At, float[] Values)> _order = new();

    public int Count => _tiles.Count;

    public float[] Get(int x, int y, Func<float[]> make)
    {
        lock (_tiles)
        {
            if (_tiles.TryGetValue((x, y), out var found))
            {
                _order.Remove(found);
                _order.AddFirst(found);
                return found.Value.Values;
            }
        }
        var values = make();
        lock (_tiles)
        {
            if (!_tiles.ContainsKey((x, y))) _tiles[(x, y)] = _order.AddFirst(((x, y), values));
            while (_tiles.Count > capacity)
            {
                _tiles.Remove(_order.Last!.Value.At);
                _order.RemoveLast();
            }
        }
        return values;
    }
}

public sealed class AiDenoiser : IDisposable
{
    public const int TileSize = 512, Overlap = 32;
    internal const int ProbeStep = 8, ProbeSide = TileSize / ProbeStep;
    private const double ProbeMinPsnr = 45, ProbeMaxSeconds = 1.0;
    private const int Values = 3 * TileSize * TileSize;

    private readonly IAiDenoiseEngine _engine;
    private readonly string? _stateFile;
    private readonly Action<Exception>? _onError;
    private readonly float[]? _reference;
    private readonly object _gate = new();
    private IAiTileBackend? _backend;
    private int _candidate;
    private volatile AiDenoiseState _state;

    public AiDenoiser(IAiDenoiseEngine engine, string? stateFile = null, Action<Exception>? onError = null, float[]? reference = null)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
        _stateFile = stateFile;
        _onError = onError;
        _reference = reference;
    }

    public static AiDenoiser? Current { get; set; }

    public static AiDenoiseFallback? Fallback { get; set; }

    public AiDenoiseState State => _state;

    public bool Broken { get; private set; }

    public bool Check()
    {
        if (_state != AiDenoiseState.Unknown) return _state == AiDenoiseState.Available;
        lock (_gate)
        {
            if (_state == AiDenoiseState.Unknown) _state = Decide() ? AiDenoiseState.Available : AiDenoiseState.Unavailable;
            return _state == AiDenoiseState.Available;
        }
    }

    private bool Decide()
    {
        var (key, verdict) = ReadState();
        if (key == _engine.Key)
        {
            // "probing" left behind means the driver took the process down during the last check.
            if (verdict is "failed" or "probing") return false;
            if (_engine.RemembersCheck && int.TryParse(verdict, NumberStyles.None, CultureInfo.InvariantCulture, out int known))
            {
                _candidate = known;
                return true;
            }
        }
        WriteState("probing");
        var reference = _reference ?? LoadReference();
        for (int candidate = 0; candidate < _engine.Candidates; candidate++)
        {
            IAiTileBackend? backend = null;
            try
            {
                backend = _engine.Open(candidate);
                if (!Passes(backend, reference)) continue;
                (_backend, backend, _candidate) = (backend, null, candidate);
                WriteState(candidate.ToString(CultureInfo.InvariantCulture));
                return true;
            }
            catch (Exception ex)
            {
                _onError?.Invoke(ex);
            }
            finally
            {
                backend?.Dispose();
            }
        }
        WriteState("failed");
        return false;
    }

    private bool Passes(IAiTileBackend backend, float[] reference)
    {
        var input = ProbeInput();
        var output = new float[Values];
        backend.Run(input, output);
        var clock = Stopwatch.StartNew();
        backend.Run(input, output);
        if (_engine.NeedsAccelerator && clock.Elapsed.TotalSeconds > ProbeMaxSeconds) return false;

        double error = 0;
        for (int c = 0, n = 0; c < 3; c++)
        for (int y = 0; y < ProbeSide; y++)
        for (int x = 0; x < ProbeSide; x++, n++)
        {
            float got = output[(c * TileSize + y * ProbeStep + ProbeStep / 2) * TileSize + x * ProbeStep + ProbeStep / 2];
            if (!float.IsFinite(got)) return false;
            double d = Math.Clamp(got, 0f, 1f) - Math.Clamp(reference[n], 0f, 1f);
            error += d * d;
        }
        return error <= reference.Length * Math.Pow(10, -ProbeMinPsnr / 10);
    }

    internal static float[] ProbeInput()
    {
        var input = new float[Values];
        for (int c = 0, n = 0; c < 3; c++)
        for (int y = 0; y < TileSize; y++)
        for (int x = 0; x < TileSize; x++, n++)
        {
            int v = (c == 0 ? x : c == 1 ? y : (x + y) / 2) * 255 / (TileSize - 1);
            if ((x - 256) * (x - 256) + (y - 256) * (y - 256) < 16000) v = v * 2 / 5;
            if (x < 128 && y < 128) v = ((x / 8 + y / 8) & 1) * 180 + 38;
            uint h = unchecked((uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(c * 83492791));
            h ^= h >> 13;
            h = unchecked(h * 0x5bd1e995u);
            h ^= h >> 15;
            input[n] = Math.Clamp(v + (int)(h % 41) - 20, 0, 255) / 255f;
        }
        return input;
    }

    private static float[] LoadReference()
    {
        using var stream = typeof(AiDenoiser).Assembly.GetManifestResourceStream("ai-denoise-probe.bin")
                           ?? throw new InvalidOperationException("The denoiser reference is missing from the program.");
        var values = new float[3 * ProbeSide * ProbeSide];
        stream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()));
        return values;
    }

    private (string Key, string Verdict) ReadState()
    {
        try
        {
            if (_stateFile != null && File.Exists(_stateFile) && File.ReadAllLines(_stateFile) is [var key, var verdict, ..])
                return (key, verdict);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return ("", "");
    }

    private void WriteState(string verdict)
    {
        if (_stateFile == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_stateFile))!);
            File.WriteAllLines(_stateFile, [_engine.Key, verdict]);
        }
        catch (IOException ex) { _onError?.Invoke(ex); }
        catch (UnauthorizedAccessException ex) { _onError?.Invoke(ex); }
    }

    public void Apply(Image<Rgb24> photo, float strength, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(photo);
        if (!(strength > 0f)) return;
        Blend(photo, new Rectangle(0, 0, photo.Width, photo.Height), photo, strength, null, progress, ct);
    }

    public Image<Rgb24> Piece(Image<Rgb24> photo, Rectangle region, float strength, AiTileCache? cache = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(photo);
        if (region.Width <= 0 || region.Height <= 0 || !new Rectangle(0, 0, photo.Width, photo.Height).Contains(region))
            throw new ArgumentOutOfRangeException(nameof(region));
        var piece = new Image<Rgb24>(region.Width, region.Height);
        try
        {
            Blend(photo, region, piece, strength, cache, null, ct);
            return piece;
        }
        catch
        {
            piece.Dispose();
            throw;
        }
    }

    internal static int[] Positions(int size)
    {
        if (size <= TileSize) return [0];
        var positions = new List<int>();
        for (int p = 0; p < size - Overlap; p += TileSize - Overlap)
        {
            int at = Math.Min(p, size - TileSize);
            if (positions.Count == 0 || positions[^1] != at) positions.Add(at);
        }
        return positions.ToArray();
    }

    // target may be the photo itself: a row is written only after every tile that reads it has run.
    private void Blend(Image<Rgb24> photo, Rectangle region, Image<Rgb24> target, float strength, AiTileCache? cache,
        IProgress<double>? progress, CancellationToken ct)
    {
        if (!Check()) throw new AiDenoiseException("The AI denoiser is not available on this device.");
        float k = Math.Clamp(strength / 100f, 0f, 1f);
        var xs = Positions(photo.Width).Where(x => x < region.Right && x + TileSize > region.Left).ToArray();
        var ys = Positions(photo.Height).Where(y => y < region.Bottom && y + TileSize > region.Top).ToArray();
        var ramp = new float[TileSize];
        for (int i = 0; i < TileSize; i++) ramp[i] = Math.Min(Math.Min(i + 1, TileSize - i) / (float)Overlap, 1f);

        int width = region.Width;
        var sum = new float[width * TileSize * 3];
        var weight = new float[width * TileSize];
        var input = new float[Values];
        int done = 0;
        for (int j = 0; j < ys.Length; j++)
        {
            int top = ys[j];
            foreach (int left in xs)
            {
                ct.ThrowIfCancellationRequested();
                float[] Make()
                {
                    Fill(photo, left, top, input);
                    var made = new float[Values];
                    Run(input, made, ct);
                    return made;
                }
                var tile = cache?.Get(left, top, Make) ?? Make();
                int fromX = Math.Max(left, region.Left), toX = Math.Min(left + TileSize, region.Right);
                int fromY = Math.Max(top, region.Top), toY = Math.Min(top + TileSize, region.Bottom);
                Parallel.For(fromY, toY, y =>
                {
                    int row = y - top;
                    for (int x = fromX; x < toX; x++)
                    {
                        int column = x - left, at = row * width + x - region.Left, from = row * TileSize + column;
                        float w = ramp[row] * ramp[column];
                        weight[at] += w;
                        sum[at * 3] += tile[from] * w;
                        sum[at * 3 + 1] += tile[TileSize * TileSize + from] * w;
                        sum[at * 3 + 2] += tile[2 * TileSize * TileSize + from] * w;
                    }
                });
                progress?.Report((double)++done / (xs.Length * ys.Length));
            }

            int end = j + 1 < ys.Length ? ys[j + 1] : top + TileSize;
            Parallel.For(Math.Max(top, region.Top), Math.Min(end, region.Bottom), y =>
            {
                var source = photo.Frames.RootFrame.DangerousGetPixelRowMemory(y).Span.Slice(region.Left, width);
                var result = target.Frames.RootFrame.DangerousGetPixelRowMemory(y - region.Top).Span;
                for (int x = 0; x < width; x++)
                {
                    int at = (y - top) * width + x;
                    var p = source[x];
                    float inverse = 255f / weight[at];
                    result[x] = new Rgb24(Mix(p.R, sum[at * 3] * inverse, k), Mix(p.G, sum[at * 3 + 1] * inverse, k),
                        Mix(p.B, sum[at * 3 + 2] * inverse, k));
                }
            });
            if (j + 1 == ys.Length) break;
            int kept = TileSize - (end - top);
            Array.Copy(sum, (end - top) * width * 3, sum, 0, kept * width * 3);
            Array.Copy(weight, (end - top) * width, weight, 0, kept * width);
            Array.Clear(sum, kept * width * 3, sum.Length - kept * width * 3);
            Array.Clear(weight, kept * width, weight.Length - kept * width);
        }
    }

    private static byte Mix(byte original, float cleaned, float k) =>
        (byte)(original + (Math.Clamp(cleaned, 0f, 255f) - original) * k + 0.5f);

    private static void Fill(Image<Rgb24> photo, int left, int top, float[] input)
    {
        static int Reflect(int i, int size)
        {
            int m = i % (2 * size);
            return m < size ? m : 2 * size - 1 - m;
        }
        Parallel.For(0, TileSize, row =>
        {
            var source = photo.Frames.RootFrame.DangerousGetPixelRowMemory(Reflect(top + row, photo.Height)).Span;
            for (int column = 0; column < TileSize; column++)
            {
                var p = source[Reflect(left + column, photo.Width)];
                int at = row * TileSize + column;
                input[at] = p.R / 255f;
                input[TileSize * TileSize + at] = p.G / 255f;
                input[2 * TileSize * TileSize + at] = p.B / 255f;
            }
        });
    }

    private void Run(float[] input, float[] output, CancellationToken ct)
    {
        lock (_gate)
        {
            ct.ThrowIfCancellationRequested();
            if (_state != AiDenoiseState.Available) throw new AiDenoiseException("The AI denoiser stopped working.");
            try
            {
                _backend ??= _engine.Open(_candidate);
                _backend.Run(input, output);
            }
            catch (Exception ex)
            {
                _state = AiDenoiseState.Unavailable;
                Broken = true;
                _backend?.Dispose();
                _backend = null;
                _onError?.Invoke(ex);
                throw new AiDenoiseException("The AI denoiser failed.", ex);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _backend?.Dispose();
            _backend = null;
        }
    }
}
