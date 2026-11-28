namespace PhSpectre.Camera;

public sealed record PtpResponse(ushort Code, uint[] Parameters, byte[]? Data);

public interface IPtpTransport : IAsyncDisposable
{
    Task<PtpResponse> ExecuteAsync(ushort operation, uint[] parameters, byte[]? dataOut, bool expectDataIn = false, CancellationToken ct = default);
}
