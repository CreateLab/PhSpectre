using PhSpectre.Camera;

namespace PhSpectre.Usb;

public static class LibUsbCameraFactory
{
    public static Task<IPtpTransport?> OpenFirstFujifilmAsync(CancellationToken ct) => Task.Run(() =>
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            return LibUsbTransport.OpenIfPresent() is { } usb ? (IPtpTransport?)new ContainerPtpTransport(usb) : null;
        }
        catch (Exception ex) when (ex is not PtpException && LibUsbTransport.MissingLibraryHint(ex) is { } hint)
        {
            throw new PtpException(hint);
        }
    }, ct);
}
