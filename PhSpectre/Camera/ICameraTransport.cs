namespace PhSpectre.Camera;

public interface ICameraTransport : IAsyncDisposable
{
    Task SendAsync(byte[] container, CancellationToken ct = default);

    Task<byte[]> ReceiveAsync(CancellationToken ct = default);
}
