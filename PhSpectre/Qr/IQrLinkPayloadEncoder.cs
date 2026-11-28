namespace PhSpectre.Qr;

public interface IQrLinkPayloadEncoder
{
    string Encode(QrLinkFields fields);
}
