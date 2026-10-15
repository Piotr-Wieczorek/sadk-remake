namespace Sadk.Convert.Jobs;

/// The places where one job uses another job's converter (map previews and font pages as PNG, map scripts through
/// the Lua converter).
static class Bridges
{
    public static byte[] PreviewToPng(byte[] bmp) => throw new NotImplementedException("BMP → PNG: textures branch");

    public static byte[] TgaToPng(byte[] tga) => throw new NotImplementedException("TGA → PNG: textures branch");

    public static byte[] ConvertLua(ConversionContext ctx, byte[] plain, string source) => throw new NotImplementedException("Lua converter: lua branch");
}
