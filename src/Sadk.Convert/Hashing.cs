using System.Security.Cryptography;

namespace Sadk.Convert;

static class Hashing
{
    public static string Sha256Hex(ReadOnlySpan<byte> data) => System.Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static string Sha256Hex(Stream data) => System.Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}
