using QRCoder;

namespace Tellie.App.Services;

/// <summary>A pairing link as a QR code picture, black on white with its quiet border.</summary>
public static class PairQr
{
    public static byte[] Png(string link)
    {
        using var data = QRCodeGenerator.GenerateQrCode(link, QRCodeGenerator.ECCLevel.M);
        using var code = new PngByteQRCode(data);
        return code.GetGraphic(8);
    }
}
