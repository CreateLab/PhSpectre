using System;
using System.Threading;
using System.Threading.Tasks;
using PhSpectre.Camera;

namespace PhSpectre.Avalonia.Services;

public static class CameraService
{
    public static Func<CancellationToken, Task<IPtpTransport?>>? TransportFactory { get; set; }

    public static bool IsSupported => TransportFactory != null;

    internal static async Task<PtpSession?> OpenAsync(CancellationToken ct)
    {
        var factory = TransportFactory;
        if (factory == null) return null;

        var transport = await factory(ct);
        if (transport == null) return null;

        var session = new PtpSession(transport);
        try
        {
            await session.OpenAsync(ct: ct);
            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }
}
