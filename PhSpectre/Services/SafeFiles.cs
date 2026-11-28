namespace PhSpectre.Services;

public static class SafeFiles
{
    public static string Unused(string folder, string name, ISet<string>? taken = null, bool avoidExisting = true)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        var path = Path.Combine(folder, name);
        for (int n = 2; (avoidExisting && File.Exists(path)) || taken?.Contains(path.ToUpperInvariant()) == true; n++)
            path = Path.Combine(folder, $"{stem} ({n}){extension}");
        taken?.Add(path.ToUpperInvariant());
        return path;
    }

    public static void KeepUnreadable(string path)
    {
        try
        {
            if (File.Exists(path)) File.Copy(path, path + ".bad", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
