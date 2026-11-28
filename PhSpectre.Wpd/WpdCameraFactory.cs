using PhSpectre.Camera;

namespace PhSpectre.Wpd;

public static class WpdCameraFactory
{
    // WPD calls need an MTA thread.
    public static Task<IPtpTransport?> OpenFirstFujifilmAsync(CancellationToken ct) => Task.Run(() =>
    {
        ct.ThrowIfCancellationRequested();
        var found = WpdTransport.ListDevices()
            .FirstOrDefault(d => d.PnpId.Contains("vid_04CB", StringComparison.OrdinalIgnoreCase));
        return found == null ? null : (IPtpTransport?)WpdTransport.Open(found);
    }, ct);
}
