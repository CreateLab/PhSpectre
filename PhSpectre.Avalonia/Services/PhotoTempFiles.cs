using System;
using System.IO;
using System.Linq;

namespace PhSpectre.Avalonia.Services;

internal static class PhotoTempFiles
{
    private static string Folder => Path.Combine(Path.GetTempPath(), "phspectre-photos");
    private static bool _cleaned;

    public static string New(string fileName)
    {
        Directory.CreateDirectory(Folder);
        return Path.Combine(Folder, $"{Guid.NewGuid()}_{Path.GetFileName(fileName)}");
    }

    // Once per process: a recreated screen must not delete photos in use.
    public static void CleanEarlierRuns()
    {
        if (_cleaned) return;
        _cleaned = true;
        try
        {
            if (Directory.Exists(Folder))
                foreach (var file in Directory.GetFiles(Folder)) Delete(file);
            if (OperatingSystem.IsAndroid())
                foreach (var file in Directory.GetFiles(Path.GetTempPath()).Where(IsOldCopy)) Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLogger.LogError("Could not clean temporary photos", e);
        }
    }

    private static bool IsOldCopy(string path)
    {
        var name = Path.GetFileName(path);
        return name.Length > 37 && name[36] == '_' && Guid.TryParse(name.AsSpan(0, 36), out _);
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
