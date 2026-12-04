using Xunit;
using PhSpectre.Services.Raw;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpecre.Tests;

[CollectionDefinition("RawDevelopment", DisableParallelization = true)]
public sealed class RawDevelopmentCollection;

[Collection("RawDevelopment")]
public sealed class RawDevelopmentTests : IDisposable
{
    private const int PreviewWidth = 64;
    private const int PreviewHeight = 48;

    static RawDevelopmentTests() => RawSupport.Register();

    public RawDevelopmentTests()
    {
        RawDevelopment.Use(null);
        RawDevelopment.Enabled = true;
    }

    public void Dispose()
    {
        RawDevelopment.Enabled = false;
        RawDevelopment.Use(null);
    }

    private static byte[] FakeRaf()
    {
        using var image = new Image<Rgb24>(PreviewWidth, PreviewHeight, new Rgb24(200, 90, 40));
        using var ms = new MemoryStream();
        image.SaveAsJpeg(ms);
        var preview = ms.ToArray();

        var file = new byte[160 + preview.Length + 8192];
        "FUJIFILMCCD-RAW 0201FF129502X-T5"u8.CopyTo(file);
        file[84] = (byte)(160 >> 24); file[85] = 0; file[86] = 0; file[87] = 160;
        preview.CopyTo(file, 160);
        return file;
    }

    private sealed class FakeDeveloper(Func<Image<Rgb24>?> develop, Func<Size?>? identify = null) : IRawDeveloper
    {
        public int DevelopCalls { get; private set; }
        public int IdentifyCalls { get; private set; }

        public Size? Identify(Stream stream)
        {
            IdentifyCalls++;
            return identify?.Invoke();
        }

        public Image<Rgb24>? Develop(Stream stream, Size? targetSize)
        {
            DevelopCalls++;
            return develop();
        }
    }

    private static Image<Rgb24> Solid(int width, int height) => new(width, height, new Rgb24(10, 120, 240));

    public static TheoryData<string> Failures => new()
    {
        "dll", "badimage", "entrypoint", "typeinit", "generic", "oom", "null", "huge"
    };

    private static Func<Image<Rgb24>?> Failure(string kind) => kind switch
    {
        "dll" => () => throw new DllNotFoundException("libraw"),
        "badimage" => () => throw new BadImageFormatException(),
        "entrypoint" => () => throw new EntryPointNotFoundException("libraw_init"),
        "typeinit" => () => throw new TypeInitializationException("Native", new DllNotFoundException("libraw")),
        "generic" => () => throw new InvalidOperationException("LibRaw: data error"),
        "oom" => () => throw new OutOfMemoryException(),
        "null" => () => null,
        _ => () => Solid(20001, 1)
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public void FailedDevelopmentFallsBackToEmbeddedPreview(string kind)
    {
        RawDevelopment.Use(new FakeDeveloper(Failure(kind)));

        using var image = Image.Load<Rgb24>(FakeRaf());

        Assert.Equal(PreviewWidth, image.Width);
        Assert.Equal(PreviewHeight, image.Height);
    }

    [Fact]
    public void WorkingDeveloperResultIsUsed()
    {
        var developer = new FakeDeveloper(() => Solid(32, 24));
        RawDevelopment.Use(developer);

        using var image = Image.Load<Rgb24>(FakeRaf());

        Assert.Equal(32, image.Width);
        Assert.Equal(24, image.Height);
        Assert.Equal(new Rgb24(10, 120, 240), image[0, 0]);
    }

    [Fact]
    public void DisabledSettingNeverCallsDeveloper()
    {
        var developer = new FakeDeveloper(() => Solid(32, 24));
        RawDevelopment.Use(developer);
        RawDevelopment.Enabled = false;

        using var image = Image.Load<Rgb24>(FakeRaf());

        Assert.Equal(PreviewWidth, image.Width);
        Assert.Equal(0, developer.DevelopCalls);
    }

    [Fact]
    public void SuppressedScopeNeverCallsDeveloper()
    {
        var developer = new FakeDeveloper(() => Solid(32, 24), () => new Size(100, 100));
        RawDevelopment.Use(developer);

        using (RawDevelopment.Suppress())
        {
            using var image = Image.Load<Rgb24>(FakeRaf());
            Assert.Equal(PreviewWidth, image.Width);
            Assert.Equal(new Size(PreviewWidth, PreviewHeight), Image.Identify(FakeRaf()).Size);
        }

        Assert.Equal(0, developer.DevelopCalls + developer.IdentifyCalls);
        using var developed = Image.Load<Rgb24>(FakeRaf());
        Assert.Equal(32, developed.Width);
    }

    [Fact]
    public void NativeLoadFailureDisablesDeveloperForTheProcess()
    {
        var developer = new FakeDeveloper(Failure("dll"));
        RawDevelopment.Use(developer);

        using (Image.Load<Rgb24>(FakeRaf())) { }
        using (Image.Load<Rgb24>(FakeRaf())) { }

        Assert.Equal(1, developer.DevelopCalls);
        Assert.False(RawDevelopment.IsAvailable);
    }

    [Fact]
    public void FailureOfOneFileDoesNotDisableDeveloper()
    {
        var developer = new FakeDeveloper(Failure("generic"));
        RawDevelopment.Use(developer);

        using (Image.Load<Rgb24>(FakeRaf())) { }
        using (Image.Load<Rgb24>(FakeRaf())) { }

        Assert.Equal(2, developer.DevelopCalls);
        Assert.True(RawDevelopment.IsAvailable);
    }

    [Fact]
    public void UseResetsTheBrokenState()
    {
        RawDevelopment.Use(new FakeDeveloper(Failure("dll")));
        using (Image.Load<Rgb24>(FakeRaf())) { }

        RawDevelopment.Use(new FakeDeveloper(() => Solid(32, 24)));

        Assert.True(RawDevelopment.IsAvailable);
    }

    [Fact]
    public void IdentifyUsesDeveloperSizeAndFallsBackToPreview()
    {
        var size = new Size(6240, 4160);
        RawDevelopment.Use(new FakeDeveloper(() => null, () => size));
        Assert.Equal(size, Image.Identify(FakeRaf()).Size);

        RawDevelopment.Use(new FakeDeveloper(() => null, () => throw new InvalidOperationException()));
        Assert.Equal(new Size(PreviewWidth, PreviewHeight), Image.Identify(FakeRaf()).Size);
    }

    [Fact]
    public void WithoutDeveloperPreviewIsUsed()
    {
        using var image = Image.Load<Rgb24>(FakeRaf());

        Assert.Equal(PreviewWidth, image.Width);
        Assert.False(RawDevelopment.IsAvailable);
    }
}
