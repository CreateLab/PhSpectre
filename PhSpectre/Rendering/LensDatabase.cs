using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using PhSpectre.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;

namespace PhSpectre.Rendering;

public sealed record LensShot(string CameraMake, string LensModel, double Focal, double Aperture, double Crop)
{
    public static LensShot? Read(string path)
    {
        try
        {
            var exif = Image.Identify(path)?.Metadata.ExifProfile;
            if (exif == null && HeifContainerReader.IsHeifFile(path)) exif = HeifContainerReader.TryReadExifProfile(path);
            return Read(exif);
        }
        catch { return null; }
    }

    public static LensShot? Read(ExifProfile? exif)
    {
        if (exif == null) return null;
        string Text(ExifTag<string> tag) => exif.TryGetValue(tag, out var v) ? v.Value?.Trim() ?? "" : "";
        string model = Text(ExifTag.LensModel);
        if (model.Length == 0) return null;
        double focal = exif.TryGetValue(ExifTag.FocalLength, out var fl) && fl.Value.Denominator != 0 ? (double)fl.Value.Numerator / fl.Value.Denominator : 0;
        double aperture = exif.TryGetValue(ExifTag.FNumber, out var fn) && fn.Value.Denominator != 0 ? (double)fn.Value.Numerator / fn.Value.Denominator : 0;
        double equivalent = exif.TryGetValue(ExifTag.FocalLengthIn35mmFilm, out var fe) ? fe.Value : 0;
        return new LensShot(Text(ExifTag.Make), model, focal, aperture, focal > 0 && equivalent > 0 ? equivalent / focal : 0);
    }
}

// Profiles come from the Lensfun database (CC BY-SA 3.0), cut down to distortion and vignetting for a few makers by scripts/gen-lens-profiles.mjs.
public sealed class LensDatabase
{
    private const double MinScore = 0.6, MountBonus = 0.05, CropTolerance = 0.04, MinCrop = 0.5, MaxCrop = 10, MinEnclosed = 0.1;
    private const int Neighbours = 4;

    private static readonly Lazy<LensDatabase?> Loaded = new(Load);
    private static readonly Regex Word = new(@"[a-z]+|\d+(?:\.\d+)?", RegexOptions.Compiled);
    private static readonly Regex ModelCode = new(@"\([a-z]\d{3}\)", RegexOptions.Compiled);
    private static readonly HashSet<string> Noise = ["mm", "f", "lens", "canon", "nikon", "corporation", "sigma", "sony", "tamron", "fujifilm", "fuji", "fujinon", "viltrox"];
    private static readonly Dictionary<string, string> Lines = new() { ["art"] = "a", ["contemporary"] = "c", ["sports"] = "s" };
    private static readonly HashSet<string> Versions = ["ii", "iii", "iv", "v", "vi", "vii", "viii", "ix", "x"];

    private sealed record Entry(string[] Names, HashSet<string>[] Tokens, string[] Mounts, double Crop, double Aspect, string Model, double[][] Distortion, double[][] Vignetting);

    private readonly List<Entry> _entries;

    private LensDatabase(List<Entry> entries) => _entries = entries;

    public static LensDatabase? Shared => Loaded.Value;

    public int Count => _entries.Count;

    public LensProfile? Find(LensShot shot)
    {
        ArgumentNullException.ThrowIfNull(shot);
        var exif = Tokens(shot.LensModel);
        if (exif.Count == 0) return null;
        string maker = shot.CameraMake.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant() ?? "";
        Entry? best = null;
        string bestName = "";
        double bestScore = 0;
        foreach (var entry in _entries)
        {
            for (int i = 0; i < entry.Names.Length; i++)
            {
                if (Score(entry.Tokens[i], exif) is not { } score) continue;
                if (maker.Length > 0 && entry.Mounts.Any(m => m.StartsWith(maker, StringComparison.OrdinalIgnoreCase))) score += MountBonus;
                if (score > bestScore) (best, bestName, bestScore) = (entry, entry.Names[i], score);
            }
        }
        return best == null || bestScore < MinScore ? null : Build(best, bestName, shot);
    }

    private static HashSet<string> Tokens(string name)
    {
        var tokens = new HashSet<string>();
        foreach (Match m in Word.Matches(ModelCode.Replace(name.ToLowerInvariant(), " ")))
        {
            string t = m.Value;
            if (char.IsDigit(t[0])) t = double.Parse(t, CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.InvariantCulture);
            else if (Noise.Contains(t)) continue;
            else if (Lines.TryGetValue(t, out var line)) t = line;
            tokens.Add(t);
        }
        return tokens;
    }

    // Every word of the database name must be in the lens name; a longer lens name may add words, but not a version or a one-letter suffix.
    private static double? Score(HashSet<string> database, HashSet<string> exif)
    {
        if (database.Count == 0 || !database.Any(t => char.IsDigit(t[0])) || !database.IsSubsetOf(exif)) return null;
        int extra = 0;
        foreach (var t in exif)
        {
            if (database.Contains(t) || char.IsDigit(t[0])) continue;
            if (t.Length == 1 || Versions.Contains(t)) return null;
            extra++;
        }
        return (double)database.Count / (database.Count + extra);
    }

    private static LensProfile? Build(Entry e, string name, LensShot shot)
    {
        double crop = shot.Crop > 0 && Math.Abs(shot.Crop / e.Crop - 1) > CropTolerance ? shot.Crop : e.Crop;
        crop = Math.Clamp(crop, MinCrop, MaxCrop);
        double r1 = 0, r2 = 0, r3 = 0, r4 = 0;
        if (shot.Focal > 0 && Interpolate(e.Distortion, shot.Focal) is { } t)
        {
            double q = e.Crop * Math.Sqrt(e.Aspect * e.Aspect + 1) / crop;
            switch (e.Model)
            {
                case "ptlens" when t.Length >= 3:
                {
                    double d = 1 - t[0] - t[1] - t[2];
                    if (d > MinEnclosed) (r3, r2, r1) = (t[0] * Math.Pow(q, 3) / Math.Pow(d, 4), t[1] * q * q / Math.Pow(d, 3), t[2] * q / (d * d));
                    break;
                }
                case "poly3" when t.Length >= 1:
                {
                    double d = 1 - t[0];
                    if (d > MinEnclosed) r2 = t[0] * q * q / Math.Pow(d, 3);
                    break;
                }
                case "poly5" when t.Length >= 2:
                    (r2, r4) = (t[0] * q * q, t[1] * Math.Pow(q, 4));
                    break;
            }
        }
        double v1 = 0, v2 = 0, v3 = 0;
        if (shot.Focal > 0 && shot.Aperture > 0 && Vignette(e.Vignetting, shot.Focal, shot.Aperture) is { } k)
        {
            double s = e.Crop / crop;
            (v1, v2, v3) = (k[0] * s * s, k[1] * Math.Pow(s, 4), k[2] * Math.Pow(s, 6));
        }
        return new LensProfile(name, r1, r2, r3, r4, v1, v2, v3).Normalized();
    }

    // Rows are [focal, terms...]; between two focal lengths the terms are blended linearly, beyond the ends the nearest row is used.
    private static double[]? Interpolate(double[][] rows, double focal)
    {
        if (rows.Length == 0) return null;
        if (focal <= rows[0][0]) return rows[0][1..];
        if (focal >= rows[^1][0]) return rows[^1][1..];
        for (int i = 1; i < rows.Length; i++)
        {
            if (focal > rows[i][0]) continue;
            double span = rows[i][0] - rows[i - 1][0], t = span > 0 ? (focal - rows[i - 1][0]) / span : 0;
            return Enumerable.Range(1, rows[i].Length - 1).Select(j => rows[i - 1][j] + (rows[i][j] - rows[i - 1][j]) * t).ToArray();
        }
        return rows[^1][1..];
    }

    // Rows are [focal, aperture, k1, k2, k3]; the nearest few in focal length and 1/aperture are blended by inverse distance.
    private static double[]? Vignette(double[][] rows, double focal, double aperture)
    {
        if (rows.Length == 0) return null;
        double scale = Math.Max(1, rows.Max(r => r[0]) - rows.Min(r => r[0]));
        var near = rows
            .Select(r => (Row: r, Dist: Math.Pow((focal - r[0]) / scale, 2) + Math.Pow(4 / aperture - 4 / r[1], 2)))
            .OrderBy(x => x.Dist).Take(Neighbours).ToArray();
        if (near[0].Dist < 1e-9) return near[0].Row[2..5];
        double total = near.Sum(x => 1 / x.Dist);
        return Enumerable.Range(2, 3).Select(j => near.Sum(x => x.Row[j] / x.Dist) / total).ToArray();
    }

    private static LensDatabase? Load()
    {
        try
        {
            using var raw = typeof(LensDatabase).Assembly.GetManifestResourceStream("lens-profiles.json.gz");
            if (raw == null) return null;
            using var zip = new GZipStream(raw, CompressionMode.Decompress);
            return Parse(zip);
        }
        catch { return null; }
    }

    internal static LensDatabase? Parse(Stream json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var entries = new List<Entry>();
            foreach (var l in doc.RootElement.GetProperty("lenses").EnumerateArray())
            {
                var names = l.GetProperty("n").EnumerateArray().Select(n => n.GetString() ?? "").Where(n => n.Length > 0).ToArray();
                if (names.Length == 0) continue;
                entries.Add(new Entry(names, names.Select(Tokens).ToArray(),
                    l.GetProperty("t").EnumerateArray().Select(m => m.GetString() ?? "").ToArray(),
                    l.GetProperty("c").GetDouble(), l.GetProperty("a").GetDouble(),
                    l.TryGetProperty("m", out var m) ? m.GetString() ?? "" : "",
                    Rows(l.GetProperty("d")), Rows(l.GetProperty("v"))));
            }
            return new LensDatabase(entries);
        }
        catch { return null; }

        static double[][] Rows(JsonElement array) => array.EnumerateArray().Select(r => r.EnumerateArray().Select(n => n.GetDouble()).ToArray()).ToArray();
    }
}
