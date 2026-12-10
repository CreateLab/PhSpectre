namespace PhSpectre.Mcp;

public static class Guides
{
    public static IReadOnlyList<string> Topics { get; } = ["basics", "portrait", "wildlife", "landscape", "night", "looks"];

    public static string Instructions => Load("instructions");

    public static string? Read(string topic)
    {
        var name = topic.Trim().ToLowerInvariant();
        return Topics.Contains(name) ? Load(name) : null;
    }

    private static string Load(string name)
    {
        using var stream = typeof(Guides).Assembly.GetManifestResourceStream($"Guides.{name}.md")
            ?? throw new InvalidOperationException($"Guide '{name}' is missing from the build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
