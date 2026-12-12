using System.Text.RegularExpressions;

namespace PhSpectre.Rendering;

public static partial class StackFrameRange
{
    public static (int From, int To) Auto(IReadOnlyList<int?> measured, int first, int last, double fraction, int smooth = 3)
    {
        if (first < 1 || last > measured.Count || first >= last)
            throw new InvalidOperationException($"Frame range {first}..{last} is outside the {measured.Count} photos of the folder.");
        var sharpness = new int?[measured.Count];
        for (int i = 0; i < measured.Count; i++)
        {
            var near = Enumerable.Range(Math.Max(0, i - smooth), Math.Min(measured.Count - 1, i + smooth) - Math.Max(0, i - smooth) + 1)
                .Select(k => measured[k]).Where(v => v.HasValue).Select(v => v!.Value).ToList();
            sharpness[i] = near.Count > 0 ? (int)near.Average() : null;
        }
        int best = first;
        for (int i = first; i <= last; i++)
            if ((sharpness[i - 1] ?? -1) > (sharpness[best - 1] ?? -1)) best = i;
        if (sharpness[best - 1] is not { } peak || peak <= 0)
            throw new InvalidOperationException("Frame sharpness could not be measured.");
        double floor = peak * Math.Clamp(fraction, 0.05, 1);
        bool Good(int i) => (sharpness[i - 1] ?? -1) >= floor;
        int from = best, to = best;
        while (from > first && Good(from - 1)) from--;
        while (to < last && Good(to + 1)) to++;
        return (from, to);
    }

    public static bool IsResultName(string path) => ResultSuffix().IsMatch(Path.GetFileNameWithoutExtension(path));

    // Next to the first frame, never over an earlier result.
    public static string ResultPath(string firstFrame)
    {
        var folder = Path.GetDirectoryName(firstFrame) ?? "";
        var stem = Path.GetFileNameWithoutExtension(firstFrame) + "_stack";
        var path = Path.Combine(folder, stem + ".jpg");
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{stem}-{n}.jpg");
        return path;
    }

    public static List<string> WithoutResults(IReadOnlyList<string> paths)
    {
        var frames = paths.Where(p => !IsResultName(p)).ToList();
        return frames.Count >= 2 ? frames : paths.ToList();
    }

    [GeneratedRegex(@"_stack(-\d+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ResultSuffix();

    public static IReadOnlyList<int> Pick(int count, int? from, int? to)
    {
        int first = from ?? 1, last = to ?? count;
        if (first < 1 || last > count || first > last)
            throw new InvalidOperationException($"Frame range {first}..{last} is outside the {count} photos of the folder (1-based, from <= to).");
        if (last - first + 1 < 2)
            throw new InvalidOperationException("At least two frames are required for a focus stack.");
        return Enumerable.Range(first - 1, last - first + 1).ToList();
    }
}
