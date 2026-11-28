using PhSpectre.Recipes;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using Xunit;

namespace PhSpecre.Tests;

public class FujiRecipeExtractorTests
{
    private static readonly FujiRecipeExtractor Extractor = new();

    internal static byte[] BuildMakerNote(params (ushort Tag, ushort Type, uint Count, byte[] Value)[] entries)
    {
        const int headerSize = 12;
        int entryTableSize = 2 + entries.Length * 12;
        int overflowStart = headerSize + entryTableSize;

        var offsets = new int[entries.Length];
        int cursor = overflowStart;
        for (int i = 0; i < entries.Length; i++)
        {
            offsets[i] = cursor;
            if (entries[i].Value.Length > 4) cursor += entries[i].Value.Length;
        }

        using var ms = new MemoryStream();
        void U16(ushort v) => ms.Write(BitConverter.GetBytes(v));
        void U32(uint v) => ms.Write(BitConverter.GetBytes(v));

        ms.Write("FUJIFILM"u8);
        U32(headerSize);

        U16((ushort)entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            var (tag, type, count, value) = entries[i];
            U16(tag);
            U16(type);
            U32(count);
            if (value.Length <= 4)
            {
                var inline = new byte[4];
                Array.Copy(value, inline, value.Length);
                ms.Write(inline);
            }
            else
            {
                U32((uint)offsets[i]);
            }
        }
        foreach (var (_, _, _, value) in entries)
            if (value.Length > 4)
                ms.Write(value);

        return ms.ToArray();
    }

    private static byte[] S32(int v) => BitConverter.GetBytes(v);
    private static byte[] U16Bytes(int v) => BitConverter.GetBytes((ushort)v);

    private static ExifProfile BuildProfile(string make, byte[]? makerNote, string model = "X-T5")
    {
        var profile = new ExifProfile();
        profile.SetValue(ExifTag.Make, make);
        profile.SetValue(ExifTag.Model, model);
        if (makerNote != null)
            profile.SetValue(ExifTag.MakerNote, makerNote);
        return profile;
    }

    [Fact]
    public void CanHandle_FujifilmMake_ReturnsTrue()
    {
        var profile = BuildProfile("FUJIFILM", makerNote: null);
        Assert.True(Extractor.CanHandle(profile));
    }

    [Fact]
    public void CanHandle_NonFujiMake_ReturnsFalse()
    {
        var profile = BuildProfile("Canon", makerNote: null);
        Assert.False(Extractor.CanHandle(profile));
    }

    [Fact]
    public void Extract_NonFujiMake_ReturnsNull()
    {
        var profile = BuildProfile("Canon", makerNote: null);
        Assert.Null(Extractor.Extract(profile));
    }

    [Fact]
    public void Extract_NoMakerNoteTag_ReturnsNull()
    {
        var profile = BuildProfile("FUJIFILM", makerNote: null);
        Assert.Null(Extractor.Extract(profile));
    }

    [Fact]
    public void Extract_FullKnownTagSet_DecodesEveryField()
    {
        var mn = BuildMakerNote(
            (0x1401, 3, 1, U16Bytes(0x0000)),
            (0x1002, 3, 1, U16Bytes(0x0000)),
            (0x100a, 9, 2, [.. S32(40), .. S32(-60)]),
            (0x1402, 3, 1, U16Bytes(0x0100)),
            (0x1041, 9, 1, S32(-32)),
            (0x1040, 9, 1, S32(16)),
            (0x1003, 3, 1, U16Bytes(0x80)),
            (0x1001, 3, 1, U16Bytes(0x2)),
            (0x100e, 3, 1, U16Bytes(0x100)),
            (0x100f, 9, 1, S32(2500)),
            (0x1047, 9, 1, S32(32)),
            (0x1048, 9, 1, S32(64)),
            (0x104e, 9, 1, S32(0)),
            (0x1049, 6, 1, [unchecked((byte)(sbyte)-5)])
        );
        var profile = BuildProfile("FUJIFILM", mn, model: "X-T5");

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal(PhSpectre.Models.RecipeSource.AutoDetected, recipe!.Source);
        Assert.Null(recipe.RecipeName);
        Assert.Equal("FUJIFILM", recipe.CameraMake);
        Assert.Equal("X-T5", recipe.CameraModel);
        Assert.Equal("Provia/Standard", recipe.FilmSimulation);
        Assert.Equal("Auto", recipe.WhiteBalance);
        Assert.Equal((2, -3), recipe.WhiteBalanceShift);
        Assert.Equal("DR100", recipe.DynamicRange);
        Assert.Equal(2m, recipe.HighlightTone);
        Assert.Equal(-1m, recipe.ShadowTone);
        Assert.Equal(1, recipe.Color);
        Assert.Equal(-2, recipe.Sharpness);
        Assert.Equal(2, recipe.NoiseReduction);
        Assert.Equal(2.5m, recipe.Clarity);
        Assert.Equal("Weak", recipe.GrainEffect);
        Assert.Equal("Strong", recipe.ColorChromeEffect);
        Assert.Equal("Off", recipe.ColorChromeFxBlue);
        Assert.Equal(-5, recipe.BwAdjustment);
    }

    [Theory]
    [InlineData(100, "DR100")]
    [InlineData(200, "DR200")]
    [InlineData(400, "DR400")]
    public void Extract_ManualDynamicRange_ResolvesPercentFromDevelopmentDynamicRangeTag(int devRaw, string expected)
    {
        var mn = BuildMakerNote(
            (0x1402, 3, 1, U16Bytes(0x0001)),
            (0x1403, 3, 1, U16Bytes((ushort)devRaw)));
        var profile = BuildProfile("FUJIFILM", mn);

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal(expected, recipe!.DynamicRange);
    }

    [Fact]
    public void Extract_ManualDynamicRange_NoDevelopmentTag_FallsBackToBareManual()
    {
        var mn = BuildMakerNote((0x1402, 3, 1, U16Bytes(0x0001)));
        var profile = BuildProfile("FUJIFILM", mn);

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal("Manual", recipe!.DynamicRange);
    }

    [Theory]
    [InlineData(80, -100, 4, -5)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(-180, 180, -9, 9)]
    public void Extract_WhiteBalanceShift_DividesRawByTwenty(int rawRed, int rawBlue, int expectedRed, int expectedBlue)
    {
        var mn = BuildMakerNote((0x100a, 9, 2, [.. S32(rawRed), .. S32(rawBlue)]));
        var profile = BuildProfile("FUJIFILM", mn);

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal((expectedRed, expectedBlue), recipe!.WhiteBalanceShift);
    }

    [Fact]
    public void Extract_WhiteBalanceShift_NotDivisibleByTwenty_ShowsRawValueAsIs()
    {
        var mn = BuildMakerNote((0x100a, 9, 2, [.. S32(15), .. S32(0)]));
        var profile = BuildProfile("FUJIFILM", mn);

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal((15, 0), recipe!.WhiteBalanceShift);
    }

    [Fact]
    public void Extract_WhiteBalanceShift_DividedResultOutOfRange_ShowsRawValueAsIs()
    {
        var mn = BuildMakerNote((0x100a, 9, 2, [.. S32(400), .. S32(0)]));
        var profile = BuildProfile("FUJIFILM", mn);

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal((400, 0), recipe!.WhiteBalanceShift);
    }

    [Fact]
    public void Extract_RealRealaAceFile_HighlightToneHalfStep_DecodesAsMinusOnePointFive()
    {
        var mn = BuildMakerNote(
            (0x1401, 3, 1, U16Bytes(0x0b00)),
            (0x1041, 9, 1, S32(24)),
            (0x1040, 9, 1, S32(32)));
        var profile = BuildProfile("FUJIFILM", mn, model: "X-T5");

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal("Reala ACE", recipe!.FilmSimulation);
        Assert.Equal(-1.5m, recipe.HighlightTone);
        Assert.Equal(-2m, recipe.ShadowTone);
    }

    [Theory]
    [InlineData(-80, 5)]
    [InlineData(-96, 6)]
    [InlineData(48, -3)]
    [InlineData(64, -4)]
    public void Extract_ToneRawValueOutsideOldTable_StillDividesBySixteen(int raw, decimal expectedDial)
    {
        var mn = BuildMakerNote((0x1041, 9, 1, S32(raw)), (0x1040, 9, 1, S32(raw)));
        var profile = BuildProfile("FUJIFILM", mn);

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal(expectedDial, recipe!.HighlightTone);
        Assert.Equal(expectedDial, recipe.ShadowTone);
    }

    [Fact]
    public void Extract_ToneRawValueNotDivisibleByEight_ShowsRawValueAsIs()
    {
        var mn = BuildMakerNote((0x1041, 9, 1, S32(-10)));
        var profile = BuildProfile("FUJIFILM", mn);

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal(-10m, recipe!.HighlightTone);
    }

    [Fact]
    public void Extract_ToneRawValueDividedResultOutOfRange_ShowsRawValueAsIs()
    {
        var mn = BuildMakerNote((0x1041, 9, 1, S32(-384)));
        var profile = BuildProfile("FUJIFILM", mn);

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal(-384m, recipe!.HighlightTone);
    }

    [Theory]
    [InlineData(0x300, "Monochrome")]
    [InlineData(0x302, "Monochrome + Ye Filter")]
    [InlineData(0x310, "Sepia")]
    [InlineData(0x500, "Acros")]
    [InlineData(0x503, "Acros + G Filter")]
    public void Extract_MonochromeFamilySaturation_OverridesFilmSimulation(int saturationRaw, string expectedSim)
    {
        var mn = BuildMakerNote(
            (0x1401, 3, 1, U16Bytes(0x200)),
            (0x1003, 3, 1, U16Bytes(saturationRaw)));
        var profile = BuildProfile("FUJIFILM", mn);

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal(expectedSim, recipe!.FilmSimulation);
    }

    [Fact]
    public void Extract_NumericSaturation_DecodesColorLevelNotRawByte()
    {
        var mn = BuildMakerNote((0x1003, 3, 1, U16Bytes(0xe0)));
        var profile = BuildProfile("FUJIFILM", mn);

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal(4, recipe!.Color);
        Assert.Null(recipe.FilmSimulation);
    }

    [Fact]
    public void Extract_UnmappedEnumValue_ReturnsUnknownStringInsteadOfThrowing()
    {
        var mn = BuildMakerNote((0x1002, 3, 1, U16Bytes(0x9999)));
        var profile = BuildProfile("FUJIFILM", mn);

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Equal("Unknown (0x9999)", recipe!.WhiteBalance);
    }

    [Fact]
    public void Extract_MissingTag_LeavesFieldNull()
    {
        var mn = BuildMakerNote((0x1002, 3, 1, U16Bytes(0x0000)));
        var profile = BuildProfile("FUJIFILM", mn);

        var recipe = Extractor.Extract(profile);

        Assert.NotNull(recipe);
        Assert.Null(recipe!.FilmSimulation);
        Assert.Null(recipe.BwAdjustment);
        Assert.Null(recipe.Clarity);
    }

    [Fact]
    public void Extract_TooShortMakerNote_ReturnsNullNotThrows()
    {
        var profile = BuildProfile("FUJIFILM", makerNote: [1, 2, 3]);
        Assert.Null(Extractor.Extract(profile));
    }

    [Fact]
    public void Extract_BadSignature_ReturnsNullNotThrows()
    {
        var bogus = new byte[32];
        "NOTFUJI!"u8.CopyTo(bogus);
        var profile = BuildProfile("FUJIFILM", bogus);
        Assert.Null(Extractor.Extract(profile));
    }

    [Fact]
    public void ParseFujiIfd_EntryWithOutOfBoundsOffset_SkipsThatEntryOnly()
    {
        var mn = BuildMakerNote(
            (0x1002, 3, 1, U16Bytes(0x0000)),
            (0x1401, 2, 200, new byte[200]));
        var truncated = mn[..(mn.Length - 150)];

        var entries = FujiRecipeExtractor.ParseFujiIfd(truncated);

        Assert.NotNull(entries);
        Assert.True(entries!.ContainsKey(0x1002));
        Assert.False(entries.ContainsKey(0x1401));
    }

    [Fact]
    public void ParseFujiIfd_TruncatedEntryTable_ReturnsPartialResultsNotNull()
    {
        var mn = BuildMakerNote(
            (0x1002, 3, 1, U16Bytes(0x0000)),
            (0x1003, 3, 1, U16Bytes(128)));
        var truncated = mn[..(mn.Length - 8)];

        var entries = FujiRecipeExtractor.ParseFujiIfd(truncated);

        Assert.NotNull(entries);
        Assert.True(entries!.ContainsKey(0x1002));
    }
}
