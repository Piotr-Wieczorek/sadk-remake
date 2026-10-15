namespace Sadk.Convert.Jobs;

/// <summary>
/// The places where one job uses another job's converter (map previews and font pages as PNG, map scripts through
/// the Lua converter).
/// </summary>
static class Bridges
{
    public static byte[] PreviewToPng(byte[] bmp) => Sadk.Formats.Images.PictureToPng.FromBmp(bmp);

    public static byte[] TgaToPng(byte[] tga) => Sadk.Formats.Images.PictureToPng.FromTga(tga);

    public static byte[] ConvertLua(ConversionContext ctx, byte[] plain, string source) => LuaJob.ConvertScript(ctx, plain, source);
}
