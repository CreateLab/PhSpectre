namespace PhSpectre.Camera;

public class PtpException : Exception
{
    public ushort? ResponseCode { get; }

    public PtpException(string message) : base(message) { }

    public PtpException(string message, ushort responseCode) : base(message)
    {
        ResponseCode = responseCode;
    }
}
