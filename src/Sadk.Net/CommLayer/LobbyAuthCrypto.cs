using System.Buffers.Binary;
using System.Security.Cryptography;
using Sadk.Net.TinCat;

namespace Sadk.Net.CommLayer;

/// <summary>
/// SAdK / TinCat lobby authentication and token cryptography (<c>lobby/sadk_lobby/crypto.py</c>,
/// <c>docs/protocol-overview.md</c> "Base login", <c>GenerateToken</c> T 1002c090 / <c>DecryptToken</c> T 1002c430)
/// [known][PROVEN]:
/// <list type="bullet">
/// <item>Lobby login (201/202): ECDH over NIST P-521 (<c>secp521r1</c>) encoded in TinCat's custom ASN.1 DER
/// keystream/reply structure, hashed with SHA-512, XORing a 32-byte Twofish shared secret.</item>
/// <item>Credentials (203/204) &amp; SessionKey (207): <c>IV(16) || Twofish-CTR(key, IV, plaintext)</c>.</item>
/// <item>UC/Village/Referee token auth (211/212/213): <c>GenerateToken</c> plaintext carrying the 212 server nonce,
/// encrypted under the 207 session key with the same <c>IV(16) || Twofish-CTR</c> framing.</item>
/// </list>
/// </summary>
public static class LobbyAuthCrypto
{
    // SHA-512 OID (2.16.840.1.101.3.4.2.3) in DER: 06 09 60 86 48 01 65 03 04 02 03
    static readonly byte[] Sha512OidDer = { 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x03 };

    const int P521CoordBytes = 66; // ceil(521 / 8) = 66

    // ---- Client-side lobby handshake (201 -> 202) ----

    /// <summary>
    /// Starts a client lobby authentication session (NETMSG 201 <c>StartAuthenticateSession</c>):
    /// generates an ephemeral P-521 keypair and returns the DER-encoded public key blob for message 201.
    /// </summary>
    public static (ECDiffieHellman ClientKey, byte[] PublicKeyBlob201) BeginClientAuth()
    {
        var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP521);
        var p = ecdh.ExportParameters(includePrivateParameters: false);
        var blob = EncodeEcPublicKeyDer(p.Q.X!, p.Q.Y!);
        return (ecdh, blob);
    }

    /// <summary>
    /// Processes the server's NETMSG 202 <c>AckAuthenticateSession</c> cipher blob on the client and recovers
    /// the 32-byte Twofish shared secret.
    /// </summary>
    public static byte[] CompleteClientAuth(ECDiffieHellman clientKey, ReadOnlySpan<byte> ackCipher202)
    {
        var (serverKeyDer, xoredSecret) = ParseReplyCipherDer(ackCipher202);
        if (xoredSecret.Length != 32)
            throw new InvalidDataException($"Expected 32-byte XORed secret in 202 reply, got {xoredSecret.Length}.");

        var (sx, sy) = ParseEcPublicKeyDer(serverKeyDer);
        using var serverPub = ImportP521PublicKey(sx, sy);
        var agreement = DeriveP521Secret(clientKey, serverPub);
        var hash = SHA512.HashData(agreement);

        var sharedSecret = new byte[32];
        for (int i = 0; i < 32; i++)
            sharedSecret[i] = (byte)(xoredSecret[i] ^ hash[i]);
        return sharedSecret;
    }

    // ---- Server-side lobby handshake (201 -> 202) ----

    /// <summary>
    /// Processes a client's NETMSG 201 public key blob on the server, returning the NETMSG 202 reply cipher blob
    /// and the freshly generated 32-byte Twofish shared secret (<c>handle_login_key</c> in <c>crypto.py</c>) [PROVEN].
    /// </summary>
    public static (byte[] ReplyCipher202, byte[] SharedSecret) ProcessClientAuth(ReadOnlySpan<byte> clientPublicKey201)
    {
        var (cx, cy) = ParseEcPublicKeyDer(clientPublicKey201);
        using var clientPub = ImportP521PublicKey(cx, cy);
        using var serverKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP521);

        var agreement = DeriveP521Secret(serverKey, clientPub);
        var hash = SHA512.HashData(agreement);

        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var xored = new byte[32];
        for (int i = 0; i < 32; i++)
            xored[i] = (byte)(sharedSecret[i] ^ hash[i]);

        var sp = serverKey.ExportParameters(includePrivateParameters: false);
        var ks = EncodeEcPublicKeyDer(sp.Q.X!, sp.Q.Y!);
        return (EncodeReplyCipherDer(ks, xored), sharedSecret);
    }

    // ---- Twofish-CTR envelope (IV[16] || ciphertext) ----

    /// <summary>Encrypts <paramref name="plaintext"/> as <c>IV(16 random) || Twofish-CTR(key, IV, plaintext)</c>.</summary>
    public static byte[] EncryptWithRandomIv(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext)
    {
        var iv = RandomNumberGenerator.GetBytes(TwofishCipher.BlockSize);
        var cipher = new TwofishCipher(key);
        var ct = cipher.TransformCtr(iv, plaintext);
        var result = new byte[iv.Length + ct.Length];
        iv.CopyTo(result, 0);
        ct.CopyTo(result, iv.Length);
        return result;
    }

    /// <summary>Decrypts <c>IV(16) || Twofish-CTR(key, IV, ciphertext)</c>.</summary>
    public static byte[] DecryptWithIv(ReadOnlySpan<byte> key, ReadOnlySpan<byte> ivAndCiphertext)
    {
        if (ivAndCiphertext.Length < TwofishCipher.BlockSize)
            throw new InvalidDataException($"Twofish ciphertext too short ({ivAndCiphertext.Length} bytes; need >= 16 for IV).");
        var cipher = new TwofishCipher(key);
        return cipher.TransformCtr(ivAndCiphertext[..TwofishCipher.BlockSize], ivAndCiphertext[TwofishCipher.BlockSize..]);
    }

    // ---- Credential blob (203 / 204) ----

    /// <summary>
    /// Normalizes a CD key as the original client does (S 0043e080): strips dashes/whitespace and uppercases.
    /// </summary>
    public static string NormalizeCdKey(string? cdKey)
    {
        if (string.IsNullOrWhiteSpace(cdKey)) return "";
        var chars = new List<char>(cdKey.Length);
        foreach (char c in cdKey)
            if (c != '-' && !char.IsWhiteSpace(c)) chars.Add(char.ToUpperInvariant(c));
        return new string(chars.ToArray());
    }

    /// <summary>
    /// Computes the 64-byte SHA-512 CD-key hash sent in <c>204 AuthenticateUser</c> and <c>213 SendToken</c>
    /// (<c>HashCDKeys</c> T 1002ba70: <c>SHA-512([0x01] || keyText)</c>) [known].
    /// </summary>
    public static byte[] HashCdKey(string? cdKey, byte keyType = 1)
    {
        var normalized = NormalizeCdKey(cdKey);
        var keyBytes = System.Text.Encoding.ASCII.GetBytes(normalized);
        var buf = new byte[1 + keyBytes.Length];
        buf[0] = keyType;
        keyBytes.CopyTo(buf, 1);
        return SHA512.HashData(buf);
    }

    /// <summary>
    /// Encodes the <c>204 AuthenticateUser</c> plaintext (<c>Authenticator::EncryptCredentials</c> T 1002b560):
    /// <c>u8 nameLen | name | u8 pwLen | password | u8 64 | SHA-512([1]||cdKey) | 128 random salt bytes</c> [known].
    /// </summary>
    public static byte[] EncodeAuthUserPlaintext(string username, string password, string? cdKey = null)
    {
        var userBytes = TinCatConstants.WireEncoding.GetBytes(username);
        var pwBytes = TinCatConstants.WireEncoding.GetBytes(password);
        if (userBytes.Length > 255 || pwBytes.Length > 255)
            throw new ArgumentException("Username and password must fit in 255 bytes.");

        var keyHash = HashCdKey(cdKey);
        var salt = RandomNumberGenerator.GetBytes(128);
        using var ms = new MemoryStream(userBytes.Length + pwBytes.Length + keyHash.Length + salt.Length + 3);
        ms.WriteByte((byte)userBytes.Length);
        ms.Write(userBytes);
        ms.WriteByte((byte)pwBytes.Length);
        ms.Write(pwBytes);
        ms.WriteByte((byte)keyHash.Length);
        ms.Write(keyHash);
        ms.Write(salt);
        return ms.ToArray();
    }

    /// <summary>
    /// Encodes the <c>203 SelfRegistration</c> plaintext (<c>Authenticator::EncryptCreateUserData</c> T 1002aee0):
    /// <c>u8 nameLen | name | u8 pwLen | password | u8 1 | u8 1 | u8 keyLen | normalizedCdKey | 128 random salt bytes</c> [known].
    /// </summary>
    public static byte[] EncodeCreateUserPlaintext(string username, string password, string? cdKey = null)
    {
        var userBytes = TinCatConstants.WireEncoding.GetBytes(username);
        var pwBytes = TinCatConstants.WireEncoding.GetBytes(password);
        var normalizedKey = System.Text.Encoding.ASCII.GetBytes(NormalizeCdKey(cdKey));
        if (userBytes.Length > 255 || pwBytes.Length > 255 || normalizedKey.Length > 255)
            throw new ArgumentException("Username, password and CD key must fit in 255 bytes.");

        var salt = RandomNumberGenerator.GetBytes(128);
        using var ms = new MemoryStream(userBytes.Length + pwBytes.Length + normalizedKey.Length + salt.Length + 5);
        ms.WriteByte((byte)userBytes.Length);
        ms.Write(userBytes);
        ms.WriteByte((byte)pwBytes.Length);
        ms.Write(pwBytes);
        ms.WriteByte(1); // keyCount
        ms.WriteByte(1); // keyType
        ms.WriteByte((byte)normalizedKey.Length);
        ms.Write(normalizedKey);
        ms.Write(salt);
        return ms.ToArray();
    }

    /// <summary>
    /// Encodes a login/registration credential blob (<c>decode_login_blob</c> in <c>crypto.py</c>):
    /// <c>u8 len + username | u8 len + password [| u8 1 | u8 1 | u8 16 | cdKey(16)]</c>.
    /// </summary>
    public static byte[] EncodeLoginBlob(string username, byte[] passwordBytes, string? cdKey = null)
    {
        var userBytes = System.Text.Encoding.ASCII.GetBytes(username);
        if (userBytes.Length > 255 || passwordBytes.Length > 255)
            throw new ArgumentException("Username and password must fit in 255 bytes.");

        using var ms = new MemoryStream();
        ms.WriteByte((byte)userBytes.Length);
        ms.Write(userBytes);
        ms.WriteByte((byte)passwordBytes.Length);
        ms.Write(passwordBytes);

        if (!string.IsNullOrEmpty(cdKey))
        {
            var keyBytes = System.Text.Encoding.ASCII.GetBytes(cdKey);
            ms.WriteByte(1);
            ms.WriteByte(1);
            ms.WriteByte((byte)keyBytes.Length);
            ms.Write(keyBytes);
        }
        return ms.ToArray();
    }

    /// <summary>Decodes a decrypted login/registration credential blob.</summary>
    public static (string Username, byte[] PasswordRaw, string? CdKey) DecodeLoginBlob(ReadOnlySpan<byte> blob)
    {
        int pos = 0;
        if (pos >= blob.Length) throw new InvalidDataException("Login blob empty.");
        int nl = blob[pos++];
        if (pos + nl > blob.Length) throw new InvalidDataException("Login blob username truncated.");
        string username = System.Text.Encoding.ASCII.GetString(blob.Slice(pos, nl));
        pos += nl;

        if (pos >= blob.Length) throw new InvalidDataException("Login blob password length missing.");
        int pl = blob[pos++];
        if (pos + pl > blob.Length) throw new InvalidDataException("Login blob password truncated.");
        byte[] pw = blob.Slice(pos, pl).ToArray();
        pos += pl;

        string? cdKey = null;
        if (pos + 3 <= blob.Length)
        {
            byte ksl = blob[pos++], kp = blob[pos++], kl = blob[pos++];
            if (ksl == 1 && kp == 1 && pos + kl <= blob.Length)
                cdKey = System.Text.Encoding.ASCII.GetString(blob.Slice(pos, kl));
        }
        return (username, pw, cdKey);
    }

    // ---- Token plaintext (211 / 212 / 213; GenerateToken T 1002c090 / DecryptToken T 1002c430) ----

    /// <summary>
    /// Builds the Authenticator token plaintext (<c>GenerateToken</c> T 1002c090):
    /// <c>u32 permId | u8 len+name | u8 len+cdKeyHash | u32 extra | u8 len+serverPw | u8 len+nonce</c> [known][PROVEN].
    /// </summary>
    public static byte[] BuildTokenPlaintext(
        uint permId,
        string name,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> cdKeyHash = default,
        ReadOnlySpan<byte> serverPassword = default,
        uint extra = 0)
    {
        var nameBytes = TinCatConstants.WireEncoding.GetBytes(name ?? "");
        using var ms = new MemoryStream();
        Span<byte> u32 = stackalloc byte[4];

        BinaryPrimitives.WriteUInt32LittleEndian(u32, permId);
        ms.Write(u32);
        WriteLenPrefixed(ms, nameBytes);
        WriteLenPrefixed(ms, cdKeyHash);
        BinaryPrimitives.WriteUInt32LittleEndian(u32, extra);
        ms.Write(u32);
        WriteLenPrefixed(ms, serverPassword);
        WriteLenPrefixed(ms, nonce);
        return ms.ToArray();
    }

    /// <summary>
    /// Parses a decrypted Authenticator token plaintext (<c>DecryptToken</c> T 1002c430) [known][PROVEN].
    /// </summary>
    public static (uint PermId, string Name, byte[] CdKeyHash, uint Extra, byte[] ServerPassword, byte[] Nonce) ParseTokenPlaintext(ReadOnlySpan<byte> plaintext)
    {
        int pos = 0;
        if (plaintext.Length < 4) throw new InvalidDataException("Token plaintext truncated.");
        uint permId = BinaryPrimitives.ReadUInt32LittleEndian(plaintext.Slice(pos, 4)); pos += 4;
        var nameBytes = ReadLenPrefixed(plaintext, ref pos);
        var cdKeyHash = ReadLenPrefixed(plaintext, ref pos);
        if (pos + 4 > plaintext.Length) throw new InvalidDataException("Token plaintext missing extra field.");
        uint extra = BinaryPrimitives.ReadUInt32LittleEndian(plaintext.Slice(pos, 4)); pos += 4;
        var serverPw = ReadLenPrefixed(plaintext, ref pos);
        var nonce = ReadLenPrefixed(plaintext, ref pos);
        return (permId, TinCatConstants.WireEncoding.GetString(nameBytes), cdKeyHash, extra, serverPw, nonce);
    }

    // ---- Custom TinCat ASN.1 DER helpers (matches lobby/sadk_lobby/crypto.py byte-for-byte) ----

    internal static byte[] EncodeEcPublicKeyDer(byte[] x, byte[] y)
    {
        using var inner = new MemoryStream();
        // BITSTRING { 0x07, 0x00 } + INTEGER 0x41 (65) + INTEGER x + INTEGER y
        inner.Write(new byte[] { 0x03, 0x02, 0x07, 0x00, 0x02, 0x01, 0x41 });
        WriteDerInteger(inner, x);
        WriteDerInteger(inner, y);
        var innerBytes = inner.ToArray();

        using var outer = new MemoryStream();
        outer.WriteByte(0x30);
        WriteDerLength(outer, innerBytes.Length);
        outer.Write(innerBytes);
        return outer.ToArray();
    }

    internal static (byte[] X, byte[] Y) ParseEcPublicKeyDer(ReadOnlySpan<byte> der)
    {
        int pos = 0;
        if (pos >= der.Length || der[pos++] != 0x30) throw new InvalidDataException("Expected ASN.1 SEQUENCE.");
        _ = ReadDerLength(der, ref pos);

        // Skip BITSTRING (0x03) and curve marker INTEGER 0x41 (0x02)
        SkipDerElement(der, ref pos, expectedTag: 0x03);
        SkipDerElement(der, ref pos, expectedTag: 0x02);

        var x = ReadDerInteger(der, ref pos);
        var y = ReadDerInteger(der, ref pos);
        return (PadOrTrimP521(x), PadOrTrimP521(y));
    }

    internal static byte[] EncodeReplyCipherDer(byte[] keystreamDer, byte[] xoredSecret)
    {
        using var inner = new MemoryStream();
        inner.Write(Sha512OidDer);
        inner.WriteByte(0x04);
        WriteDerLength(inner, keystreamDer.Length);
        inner.Write(keystreamDer);
        inner.WriteByte(0x04);
        WriteDerLength(inner, xoredSecret.Length);
        inner.Write(xoredSecret);
        var innerBytes = inner.ToArray();

        using var outer = new MemoryStream();
        outer.WriteByte(0x30);
        WriteDerLength(outer, innerBytes.Length);
        outer.Write(innerBytes);
        return outer.ToArray();
    }

    internal static (byte[] KeystreamDer, byte[] XoredSecret) ParseReplyCipherDer(ReadOnlySpan<byte> der)
    {
        int pos = 0;
        if (pos >= der.Length || der[pos++] != 0x30) throw new InvalidDataException("Expected outer SEQUENCE in 202 reply.");
        _ = ReadDerLength(der, ref pos);
        SkipDerElement(der, ref pos, expectedTag: 0x06); // SHA-512 OID
        var ks = ReadDerOctetString(der, ref pos);
        var sec = ReadDerOctetString(der, ref pos);
        return (ks, sec);
    }

    static ECDiffieHellman ImportP521PublicKey(byte[] x, byte[] y) =>
        ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP521,
            Q = new ECPoint { X = PadOrTrimP521(x), Y = PadOrTrimP521(y) },
        });

    static byte[] DeriveP521Secret(ECDiffieHellman local, ECDiffieHellman remotePublic)
    {
        var raw = local.DeriveRawSecretAgreement(remotePublic.PublicKey);
        return PadOrTrimP521(raw);
    }

    static byte[] PadOrTrimP521(byte[] bytes)
    {
        int start = 0;
        while (start < bytes.Length - 1 && bytes[start] == 0 && bytes.Length - start > P521CoordBytes)
            start++;
        int len = bytes.Length - start;
        if (len == P521CoordBytes) return start == 0 ? bytes : bytes[start..];
        if (len > P521CoordBytes) throw new InvalidDataException($"P-521 coordinate too large ({len} bytes).");
        var padded = new byte[P521CoordBytes];
        Buffer.BlockCopy(bytes, start, padded, P521CoordBytes - len, len);
        return padded;
    }

    static void WriteDerLength(Stream s, int length)
    {
        if (length < 0x80) s.WriteByte((byte)length);
        else if (length < 0x100) { s.WriteByte(0x81); s.WriteByte((byte)length); }
        else { s.WriteByte(0x82); s.WriteByte((byte)(length >> 8)); s.WriteByte((byte)(length & 0xFF)); }
    }

    static int ReadDerLength(ReadOnlySpan<byte> der, ref int pos)
    {
        if (pos >= der.Length) throw new InvalidDataException("DER length truncated.");
        byte first = der[pos++];
        if ((first & 0x80) == 0) return first;
        int count = first & 0x7F;
        if (count == 0 || count > 4 || pos + count > der.Length) throw new InvalidDataException("Invalid DER length.");
        int len = 0;
        for (int i = 0; i < count; i++) len = (len << 8) | der[pos++];
        return len;
    }

    static void WriteDerInteger(Stream s, byte[] unsignedBigEndian)
    {
        int start = 0;
        while (start < unsignedBigEndian.Length - 1 && unsignedBigEndian[start] == 0) start++;
        bool needZero = (unsignedBigEndian[start] & 0x80) != 0;
        int len = (unsignedBigEndian.Length - start) + (needZero ? 1 : 0);
        s.WriteByte(0x02);
        WriteDerLength(s, len);
        if (needZero) s.WriteByte(0);
        s.Write(unsignedBigEndian, start, unsignedBigEndian.Length - start);
    }

    static byte[] ReadDerInteger(ReadOnlySpan<byte> der, ref int pos)
    {
        if (pos >= der.Length || der[pos++] != 0x02) throw new InvalidDataException("Expected ASN.1 INTEGER.");
        int len = ReadDerLength(der, ref pos);
        if (pos + len > der.Length) throw new InvalidDataException("DER INTEGER truncated.");
        var result = der.Slice(pos, len).ToArray();
        pos += len;
        return result;
    }

    static byte[] ReadDerOctetString(ReadOnlySpan<byte> der, ref int pos)
    {
        if (pos >= der.Length || der[pos++] != 0x04) throw new InvalidDataException("Expected ASN.1 OCTET STRING.");
        int len = ReadDerLength(der, ref pos);
        if (pos + len > der.Length) throw new InvalidDataException("DER OCTET STRING truncated.");
        var result = der.Slice(pos, len).ToArray();
        pos += len;
        return result;
    }

    static void SkipDerElement(ReadOnlySpan<byte> der, ref int pos, byte expectedTag)
    {
        if (pos >= der.Length || der[pos++] != expectedTag)
            throw new InvalidDataException($"Expected ASN.1 tag 0x{expectedTag:X2}.");
        int len = ReadDerLength(der, ref pos);
        if (pos + len > der.Length) throw new InvalidDataException("DER element truncated.");
        pos += len;
    }

    static void WriteLenPrefixed(Stream ms, ReadOnlySpan<byte> data)
    {
        if (data.Length > 255) throw new ArgumentException("Token field exceeds 255 bytes.");
        ms.WriteByte((byte)data.Length);
        ms.Write(data);
    }

    static byte[] ReadLenPrefixed(ReadOnlySpan<byte> data, ref int pos)
    {
        if (pos >= data.Length) throw new InvalidDataException("Token length-prefixed field truncated.");
        int len = data[pos++];
        if (pos + len > data.Length) throw new InvalidDataException($"Token field of {len} bytes truncated.");
        var result = data.Slice(pos, len).ToArray();
        pos += len;
        return result;
    }
}
