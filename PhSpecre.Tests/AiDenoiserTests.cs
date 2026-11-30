using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using PhSpectre.ColorGrading;
using PhSpectre.Denoise;
using PhSpectre.Rendering;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Xunit;

namespace PhSpecre.Tests;

[CollectionDefinition(nameof(AiDenoiserTests), DisableParallelization = true)]
[Collection(nameof(AiDenoiserTests))]
public class AiDenoiserTests : IDisposable
{
    private const int Tile = AiDenoiser.TileSize;

    private readonly string _folder = Directory.CreateTempSubdirectory("ai-denoise").FullName;

    public void Dispose()
    {
        AiDenoiser.Current = null;
        Directory.Delete(_folder, true);
    }

    private sealed class Engine(Action<float[], float[]> run) : IAiDenoiseEngine
    {
        public string Key { get; set; } = "k1";
        public int Candidates { get; set; } = 1;
        public bool NeedsAccelerator { get; set; }
        public bool RemembersCheck { get; set; } = true;
        public int Opened, Runs;
        public Func<int, Action<float[], float[]>>? PerCandidate;

        public IAiTileBackend Open(int candidate)
        {
            Opened++;
            return new Backend(this, PerCandidate?.Invoke(candidate) ?? run);
        }

        private sealed class Backend(Engine owner, Action<float[], float[]> run) : IAiTileBackend
        {
            public void Run(float[] input, float[] output)
            {
                owner.Runs++;
                run(input, output);
            }

            public void Dispose() { }
        }
    }

    private static void Same(float[] input, float[] output) => input.CopyTo(output, 0);

    private static float[] ProbeReference()
    {
        var input = AiDenoiser.ProbeInput();
        const int step = AiDenoiser.ProbeStep, side = AiDenoiser.ProbeSide;
        var reference = new float[3 * side * side];
        for (int c = 0, n = 0; c < 3; c++)
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++, n++)
            reference[n] = input[(c * Tile + y * step + step / 2) * Tile + x * step + step / 2];
        return reference;
    }

    private string StateFile => Path.Combine(_folder, "state.txt");

    private AiDenoiser Checked(Engine engine)
    {
        var denoiser = new AiDenoiser(engine, reference: ProbeReference());
        Assert.True(denoiser.Check());
        return denoiser;
    }

    private static Image<Rgb24> Photo(int width, int height)
    {
        var photo = new Image<Rgb24>(width, height);
        var random = new Random(width * 31 + height);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            photo[x, y] = new Rgb24((byte)random.Next(20, 220), (byte)(x % 200), (byte)(y % 200));
        return photo;
    }

    private static void AssertSame(Image<Rgb24> expected, Image<Rgb24> actual, int shift = 0)
    {
        Assert.Equal(expected.Size, actual.Size);
        for (int y = 0; y < expected.Height; y++)
        for (int x = 0; x < expected.Width; x++)
        {
            var p = expected[x, y];
            var want = new Rgb24((byte)Math.Min(255, p.R + shift), (byte)Math.Min(255, p.G + shift), (byte)Math.Min(255, p.B + shift));
            if (want != actual[x, y]) Assert.Fail($"{x},{y}: expected {want}, got {actual[x, y]}");
        }
    }

    [Fact]
    public void Positions_MatchTheTrainingScript()
    {
        Assert.Equal([0], AiDenoiser.Positions(300));
        Assert.Equal([0], AiDenoiser.Positions(512));
        Assert.Equal([0, 1], AiDenoiser.Positions(513));
        Assert.Equal([0, 480, 488], AiDenoiser.Positions(1000));
        Assert.Equal([0, 480], AiDenoiser.Positions(992));
    }

    [Theory]
    [InlineData(70, 40)]
    [InlineData(512, 512)]
    [InlineData(1000, 700)]
    [InlineData(1500, 300)]
    public void Apply_WithAModelThatChangesNothing_KeepsEveryPixel(int width, int height)
    {
        using var denoiser = Checked(new Engine(Same));
        using var photo = Photo(width, height);
        using var result = photo.Clone();
        denoiser.Apply(result, 100);
        AssertSame(photo, result);
    }

    [Theory]
    [InlineData(100, 10)]
    [InlineData(50, 5)]
    [InlineData(0, 0)]
    public void Apply_MixesByStrength_WithoutSeams(float strength, int shift)
    {
        bool probing = true;
        using var denoiser = Checked(new Engine((input, output) =>
        {
            for (int i = 0; i < input.Length; i++) output[i] = input[i] + (probing ? 0f : 10f / 255f);
        }));
        probing = false;
        using var photo = Photo(1100, 1000);
        using var result = photo.Clone();
        denoiser.Apply(result, strength);
        AssertSame(photo, result, shift);
    }

    [Fact]
    public void Piece_MatchesTheSameAreaOfAFullRender_AndReusesTiles()
    {
        var engine = new Engine(Same);
        bool probing = true;
        engine.PerCandidate = _ => (input, output) =>
        {
            float mean = probing ? 0f : input.Take(Tile * Tile).Average();
            for (int i = 0; i < input.Length; i++) output[i] = input[i] * (1f - mean * 0.5f);
        };
        using var denoiser = Checked(engine);
        probing = false;
        using var photo = Photo(1400, 1200);
        for (int y = 0; y < 600; y++)
        for (int x = 0; x < 700; x++)
            photo[x, y] = new Rgb24(250, 250, 250);
        using var full = photo.Clone();
        denoiser.Apply(full, 70);

        var cache = new AiTileCache();
        var region = new Rectangle(400, 380, 640, 560);
        using var piece = denoiser.Piece(photo, region, 70, cache);
        using var expected = full.Clone(c => c.Crop(region));
        AssertSame(expected, piece);

        int runs = engine.Runs;
        using var again = denoiser.Piece(photo, region, 30, cache);
        Assert.Equal(runs, engine.Runs);
    }

    [Fact]
    public void TileCache_DropsTheOldestTile()
    {
        var cache = new AiTileCache(2);
        int made = 0;
        float[] Make() { made++; return []; }
        cache.Get(0, 0, Make);
        cache.Get(1, 0, Make);
        cache.Get(0, 0, Make);
        cache.Get(2, 0, Make);
        cache.Get(0, 0, Make);
        cache.Get(1, 0, Make);
        Assert.Equal((4, 2), (made, cache.Count));
    }

    [Fact]
    public void Apply_ReportsProgress_AndStopsWhenCancelled()
    {
        var engine = new Engine(Same);
        using var denoiser = Checked(engine);
        using var photo = Photo(1500, 1000);
        using var cancel = new CancellationTokenSource();
        var seen = new List<double>();
        int before = engine.Runs;
        Assert.Throws<OperationCanceledException>(() => denoiser.Apply(photo, 100, new Report(v =>
        {
            seen.Add(v);
            if (seen.Count == 2) cancel.Cancel();
        }), cancel.Token));
        Assert.Equal(2, engine.Runs - before);
        Assert.True(seen[1] > seen[0]);
        Assert.Equal(AiDenoiseState.Available, denoiser.State);
    }

    private sealed class Report(Action<double> report) : IProgress<double>
    {
        void IProgress<double>.Report(double value) => report(value);
    }

    [Fact]
    public void Check_RejectsWrongOutput_NaN_AndErrors()
    {
        foreach (var bad in new Action<float[], float[]>[]
                 {
                     (_, output) => Array.Fill(output, 0.5f),
                     (_, output) => Array.Fill(output, float.NaN),
                     (_, _) => throw new InvalidOperationException("driver"),
                 })
        {
            var denoiser = new AiDenoiser(new Engine(bad), reference: ProbeReference());
            Assert.False(denoiser.Check());
            Assert.False(denoiser.Broken);
        }
    }

    [Fact]
    public void Check_RejectsASlowAccelerator_ButNotASlowProcessor()
    {
        void Slow(float[] input, float[] output)
        {
            Thread.Sleep(1100);
            Same(input, output);
        }
        Assert.False(new AiDenoiser(new Engine(Slow) { NeedsAccelerator = true }, reference: ProbeReference()).Check());
        Assert.True(new AiDenoiser(new Engine(Slow), reference: ProbeReference()).Check());
    }

    [Fact]
    public void Check_TakesTheNextCandidate()
    {
        var engine = new Engine(Same) { Candidates = 2 };
        engine.PerCandidate = c => c == 0 ? (_, _) => throw new InvalidOperationException() : Same;
        var denoiser = new AiDenoiser(engine, StateFile, reference: ProbeReference());
        Assert.True(denoiser.Check());
        Assert.Equal(["k1", "1"], File.ReadAllLines(StateFile));
    }

    [Fact]
    public void Check_IsRemembered_UntilTheKeyChanges()
    {
        var first = new Engine(Same);
        Assert.True(new AiDenoiser(first, StateFile, reference: ProbeReference()).Check());

        var second = new Engine(Same);
        Assert.True(new AiDenoiser(second, StateFile, reference: ProbeReference()).Check());
        Assert.Equal(0, second.Opened);

        var changed = new Engine(Same) { Key = "k2" };
        Assert.True(new AiDenoiser(changed, StateFile, reference: ProbeReference()).Check());
        Assert.Equal(1, changed.Opened);

        var everyTime = new Engine(Same) { Key = "k2", RemembersCheck = false };
        Assert.True(new AiDenoiser(everyTime, StateFile, reference: ProbeReference()).Check());
        Assert.Equal(1, everyTime.Opened);
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("probing")]
    public void Check_DoesNotTouchADriverThatFailedOrCrashedBefore(string verdict)
    {
        File.WriteAllLines(StateFile, ["k1", verdict]);
        var engine = new Engine(Same);
        Assert.False(new AiDenoiser(engine, StateFile, reference: ProbeReference()).Check());
        Assert.Equal(0, engine.Opened);
    }

    [Fact]
    public void RuntimeFailure_FailsTheRender_InsteadOfSavingWithoutDenoising()
    {
        bool broken = false;
        AiDenoiser.Current = Checked(new Engine((input, output) =>
        {
            if (broken) throw new InvalidOperationException("lost device");
            Same(input, output);
        }));
        broken = true;
        var settings = new PhotoAdjust { AiDenoise = 100 };
        Assert.Throws<AiDenoiseException>(() => PhotoPipeline.Develop(Photo(100, 100), settings, null).Dispose());
        Assert.True(AiDenoiser.Current.Broken);
        Assert.Throws<AiDenoiseException>(() => PhotoPipeline.Develop(Photo(100, 100), settings, null).Dispose());
    }

    [Fact]
    public void Pipeline_DenoisesOnExport_AndNeverInPreviewRendering()
    {
        var engine = new Engine(Same);
        AiDenoiser.Current = Checked(engine);
        var settings = new PhotoAdjust { AiDenoise = 80, NoiseLuma = 20 };
        int before = engine.Runs;
        using var photo = Photo(300, 200);
        using (settings.Render(photo)) { }
        using (settings.CleaningOnly().Render(photo)) { }
        Assert.Equal(before, engine.Runs);
        using (PhotoPipeline.Develop(photo.Clone(), settings, null)) { }
        Assert.Equal(before + 1, engine.Runs);
    }

    [Fact]
    public void Setting_IsSeparateFromCleaning_AndOldEditsHaveItOff()
    {
        var settings = new PhotoAdjust { AiDenoise = 150 };
        Assert.True(settings.HasAiDenoise);
        Assert.True(settings.HasEffects);
        Assert.False(settings.HasCleaning);
        Assert.False(settings.IsNoOp);
        Assert.Equal(100, settings.Normalized().AiDenoise);
        Assert.Equal(0, settings.WithoutCleaning().AiDenoise);
        Assert.True(settings.CleaningOnly().IsNoOp);
        Assert.Equal(0, JsonSerializer.Deserialize<PhotoAdjust>("{\"NoiseLuma\":10}")!.AiDenoise);
    }

    [Fact]
    public void SavedLook_BringsItsDenoising_AtItsStrength()
    {
        var look = new SavedLook { Name = "n", Adjust = new PhotoAdjust { AiDenoise = 80 } };
        Assert.Equal(40, new GradeStack { Saved = look, SavedStrength = 0.5f }.AiDenoise);
        Assert.Equal(0, new GradeStack { Saved = look, SavedEnabled = false }.AiDenoise);
    }

    [Fact]
    public void BundledModel_PassesTheCheck_OnTheProcessor()
    {
        Exception? failure = null;
        var path = Path.Combine(AppContext.BaseDirectory, "denoiser.onnx");
        using var denoiser = new AiDenoiser(
            new OnnxDenoiseEngine("test", () => File.ReadAllBytes(path), _ => new SessionOptions()) { NeedsAccelerator = false },
            onError: ex => failure = ex);
        Assert.True(denoiser.Check(), failure?.ToString());
        using var photo = Photo(200, 150);
        denoiser.Apply(photo, 100);
        Assert.Null(failure);
    }
}
