using System.Security.Cryptography;
using System.Text;
using API.Services.Export;

namespace API.Services.Sharing;

// Keys and encryption of shared protocols. The viewer (HvO-Connect-Share) does the same in the browser, so changes
// must be made in both.
// master = PBKDF2-HMAC-SHA256(code, salt, iterations, 32 bytes)
// key = HKDF-SHA256(master, salt, "hvo-share-enc-v1", 32 bytes), used for the file
// verifier = HKDF-SHA256(master, salt, "hvo-share-auth-v1", 32 bytes), sent to the server, which only stores its hash
public static class ProtocolShareCrypto
{
    // Without 0, 1, I and O, because they are easy to mix up.
    public const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    public const int SaltSize = 16;
    public const int KeySize = 32;

    private static readonly byte[] EncInfo = "hvo-share-enc-v1"u8.ToArray();
    private static readonly byte[] AuthInfo = "hvo-share-auth-v1"u8.ToArray();

    public static string GenerateRandomString(int length)
    {
        var chars = new char[length];
        for (var i = 0; i < length; i++)
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return new string(chars);
    }

    // Changes the input to upper case without spaces and separators. Null if it contains other characters.
    public static string? NormalizeCode(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        var sb = new StringBuilder(input.Length);
        foreach (var c in input)
        {
            if (c is '-' or ' ' or '\t' or '_')
                continue;
            var upper = char.ToUpperInvariant(c);
            if (Alphabet.IndexOf(upper, StringComparison.Ordinal) < 0)
                return null;
            sb.Append(upper);
        }

        return sb.Length == 0 ? null : sb.ToString();
    }

    public static (byte[] Key, byte[] Verifier) DeriveKeys(string canonicalCode, byte[] salt, int iterations)
    {
        var master = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(canonicalCode), salt, iterations,
            HashAlgorithmName.SHA256, KeySize);
        try
        {
            var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, master, KeySize, salt, EncInfo);
            var verifier = HKDF.DeriveKey(HashAlgorithmName.SHA256, master, KeySize, salt, AuthInfo);
            return (key, verifier);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(master);
        }
    }

    public static byte[] HashVerifier(byte[] verifier) => SHA256.HashData(verifier);

    public static byte[] Encrypt(byte[] plaintext, byte[] key)
    {
        using var output = new MemoryStream();
        using (var enc = AesGcmChunkedStream.CreateEncryptingStream(output, key))
        {
            enc.Write(plaintext, 0, plaintext.Length);
        }

        return output.ToArray();
    }

    public static byte[] Decrypt(byte[] ciphertext, byte[] key)
    {
        using var input = new MemoryStream(ciphertext);
        using var dec = AesGcmChunkedStream.CreateDecryptingStream(input, key);
        using var output = new MemoryStream();
        dec.CopyTo(output);
        return output.ToArray();
    }
}
