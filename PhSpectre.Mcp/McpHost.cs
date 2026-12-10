using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PhSpectre.Avalonia.Services;

namespace PhSpectre.Mcp;

public static class McpHost
{
    private static WebApplication? _app;

    public static void Register()
    {
        McpBridge.Start = StartAsync;
        McpBridge.Stop = StopAsync;
    }

    private static async Task<string?> StartAsync(AppAutomation automation, int port)
    {
        await StopAsync();
        try
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
            builder.Services.AddSingleton(automation);
            builder.Services.AddMcpServer(o =>
                {
                    o.ServerInfo = new() { Name = "PhSpectre", Version = "1.0.0" };
                    o.ServerInstructions = Guides.Instructions;
                })
                .WithHttpTransport(o => o.Stateless = true)
                .WithTools<PhSpectreTools>();

            var app = builder.Build();
            app.Use(LoopbackOnly(port));
            app.MapMcp("/mcp");
            await app.StartAsync();
            _app = app;
            return null;
        }
        catch (Exception ex)
        {
            return ex is IOException or System.Net.Sockets.SocketException || ex.InnerException is System.Net.Sockets.SocketException
                ? $"Port {port} is busy."
                : ex.Message;
        }
    }

    private static async Task StopAsync()
    {
        var app = Interlocked.Exchange(ref _app, null);
        if (app == null) return;
        await app.StopAsync();
        await app.DisposeAsync();
    }

    private static Func<HttpContext, RequestDelegate, Task> LoopbackOnly(int port) => (context, next) =>
    {
        var host = context.Request.Host;
        var hostOk = host.Port == port && host.Host is "127.0.0.1" or "localhost" or "[::1]";
        var origin = context.Request.Headers.Origin.ToString();
        var originOk = origin.Length == 0
            || Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.IsLoopback;
        if (hostOk && originOk) return next(context);
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
}
