using Xunit;
using PhSpectre.Raw;
using PhSpectre.Services.Raw;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpecre.Tests;

[Collection("RawDevelopment")]
public sealed class LibRawIntegrationTests : IDisposable
{
    static LibRawIntegrationTests() => RawSupport.Register();

    public LibRawIntegrationTests()
    {
        RawDevelopment.Use(null);
        LibRawSupport.TryRegister();
        RawDevelopment.Enabled = true;
    }

    public void Dispose()
    {
        RawDevelopment.Enabled = false;
        RawDevelopment.Use(null);
    }

    private static byte[] FakeRaf()
    {
        using var image = new Image<Rgb24>(64, 48, new Rgb24(200, 90, 40));
        using var ms = new MemoryStream();
        image.SaveAsJpeg(ms);
        var preview = ms.ToArray();

        var file = new byte[160 + preview.Length + 8192];
        "FUJIFILMCCD-RAW 0201FF129502X-T5"u8.CopyTo(file);
        file[84] = (byte)(160 >> 24); file[85] = 0; file[86] = 0; file[87] = 160;
        preview.CopyTo(file, 160);
        return file;
    }

    [Fact]
    public void RegistrationNeverThrows()
    {
        var registered = LibRawSupport.TryRegister();

        Assert.Equal(registered, RawDevelopment.IsAvailable);
        Assert.Equal(registered, !string.IsNullOrEmpty(LibRawSupport.Version));
    }

    [Fact]
    public void FileThatLibRawRejectsFallsBackToPreview()
    {
        using var image = Image.Load<Rgb24>(FakeRaf());

        Assert.Equal(64, image.Width);
        Assert.Equal(48, image.Height);
    }

    [Fact]
    public void IdentifyOfFileThatLibRawRejectsFallsBackToPreview()
    {
        Assert.Equal(new Size(64, 48), Image.Identify(FakeRaf()).Size);
    }

    [Fact]
    public void ParallelCallersAreServedOneByOne()
    {
        var data = FakeRaf();
        var sizes = new Size[64];

        Parallel.For(0, sizes.Length, new ParallelOptions { MaxDegreeOfParallelism = 16 },
            i => sizes[i] = Image.Identify(data).Size);

        Assert.All(sizes, size => Assert.Equal(new Size(64, 48), size));
    }
}
