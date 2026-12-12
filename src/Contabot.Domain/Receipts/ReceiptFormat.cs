namespace Contabot.Domain.Receipts;

/// <summary>
/// Formatos admitidos como comprobante. Se identifican por el CONTENIDO (cabecera del archivo), nunca por la
/// extensión ni por el tipo que declara el navegador: lo que se guarda es lo que se sirve después.
/// </summary>
public static class ReceiptFormat
{
    public const string Jpeg = "image/jpeg";
    public const string Png = "image/png";
    public const string WebP = "image/webp";
    public const string Heic = "image/heic";
    public const string Pdf = "application/pdf";

    private static readonly string[] HeicBrands = ["heic", "heix", "hevc", "hevx", "heim", "heis", "mif1", "msf1"];

    // Bytes literales (no «u8»: un literal UTF-8 codificaría 0xFF o 0x89 como dos bytes).
    private static ReadOnlySpan<byte> JpegMagic => [0xFF, 0xD8, 0xFF];
    private static ReadOnlySpan<byte> PngMagic => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Tipo de contenido si es un formato admitido; <c>null</c> en caso contrario.</summary>
    public static string? Detect(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith(JpegMagic)) return Jpeg;
        if (data.StartsWith(PngMagic)) return Png;
        if (data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8)) return WebP;
        if (data.Length >= 12 && data.Slice(4, 4).SequenceEqual("ftyp"u8) && IsHeicBrand(data.Slice(8, 4))) return Heic;
        // La especificación admite algo de basura antes de «%PDF-», pero no más de 1 KiB.
        if (data[..Math.Min(data.Length, 1024)].IndexOf("%PDF-"u8) >= 0) return Pdf;
        return null;
    }

    /// <summary>Los navegadores pueden mostrar estos tipos en una miniatura (HEIC solo Safari: se omite).</summary>
    public static bool IsPreviewableImage(string contentType) => contentType is Jpeg or Png or WebP;

    public static string Extension(string contentType) => contentType switch
    {
        Jpeg => ".jpg",
        Png => ".png",
        WebP => ".webp",
        Heic => ".heic",
        Pdf => ".pdf",
        _ => string.Empty,
    };

    private static bool IsHeicBrand(ReadOnlySpan<byte> brand)
    {
        foreach (var known in HeicBrands)
            if (brand.SequenceEqual(System.Text.Encoding.ASCII.GetBytes(known))) return true;
        return false;
    }
}
