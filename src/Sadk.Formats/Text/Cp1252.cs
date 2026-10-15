namespace Sadk.Formats.Text;

/// <summary>
/// Windows-1252, the code page of the original's texts and font glyph ids (formats-inventory.md §3.6, §3.9).
/// Written out so that no code-page provider is needed: 0x80-0x9F map through the table, every other byte is its
/// Latin-1 code point. The five undefined bytes (0x81, 0x8D, 0x8F, 0x90, 0x9D) keep their own value, as Windows'
/// <c>MultiByteToWideChar</c> does.
/// </summary>
public static class Cp1252
{
    static readonly char[] High =
    {
        '€', '\u0081', '‚', 'ƒ', '„', '…', '†', '‡',
        'ˆ', '‰', 'Š', '‹', 'Œ', '\u008D', 'Ž', '\u008F',
        '\u0090', '‘', '’', '“', '”', '•', '–', '—',
        '˜', '™', 'š', '›', 'œ', '\u009D', 'ž', 'Ÿ',
    };

    public static char ToChar(byte b) => b is >= 0x80 and <= 0x9F ? High[b - 0x80] : (char)b;

    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        var chars = new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++) chars[i] = ToChar(bytes[i]);
        return new string(chars);
    }
}
