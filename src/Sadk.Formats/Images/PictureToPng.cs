namespace Sadk.Formats.Images;

/// One-call conversions of the installation's plain pictures to PNG (docs/remake/assets.md §6.1): top-left origin,
/// the texels exact. Used by the image job, the map job (previews) and the font job (font pages).
public static class PictureToPng
{
    /// A TGA (types 2, 3, 10, 11): grey for 8-bit greyscale, RGB for 24-bit, RGBA for 32-bit.
    public static byte[] FromTga(byte[] tga)
    {
        var img = TgaImage.Parse(tga);
        var type = img.Greyscale ? PngColorType.Grey : img.PixelDepth == 32 ? PngColorType.Rgba : PngColorType.Rgb;
        return PngWriter.EncodeArgb(img.Width, img.Height, img.Argb, type);
    }

    /// A BI_RGB BMP of 24 or 32 bits as RGB: the fourth byte of a 32-bit BMP is unused, the picture opaque (the map
    /// previews, formats-inventory.md §3.13).
    public static byte[] FromBmp(byte[] bmp)
    {
        var img = BmpImage.Parse(bmp);
        return PngWriter.EncodeArgb(img.Width, img.Height, img.Argb, PngColorType.Rgb);
    }
}
