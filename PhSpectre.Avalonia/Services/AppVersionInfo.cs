using System;
using System.Reflection;

namespace PhSpectre.Avalonia.Services;

public static class AppVersionInfo
{
    public static string DisplayVersion { get; }
    public static string? BuildSha { get; }
    public static Version? Version { get; }

    static AppVersionInfo()
    {
        var raw = typeof(AppVersionInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        var plusIndex = raw?.IndexOf('+') ?? -1;
        var versionPart = plusIndex >= 0 ? raw![..plusIndex] : raw;
        BuildSha = plusIndex >= 0 ? raw![(plusIndex + 1)..] : null;

        if (versionPart != null && System.Version.TryParse(versionPart, out var parsed))
        {
            Version = parsed;
            DisplayVersion = versionPart;
        }
        else
        {
            Version = null;
            DisplayVersion = "dev";
        }
    }
}
