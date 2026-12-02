using System;
using System.Threading.Tasks;

namespace PhSpectre.Avalonia.Services;

public enum McpStatus { Off, Starting, Running, Error }

public static class McpBridge
{
    public const int Port = 8765;

    public static Func<AppAutomation, int, Task<string?>>? Start { get; set; }
    public static Func<Task>? Stop { get; set; }

    public static bool IsAvailable => Start != null && Stop != null;

    public static string Url => $"http://127.0.0.1:{Port}/mcp";
}
