using System.Security.Cryptography;
using API.Services.Sharing;
using Xunit;

namespace API.Tests.Sharing;

public class ProtocolShareCryptoTests
{
    [Fact]
    public void Alphabet_HasExactly32DistinctUnambiguousSymbols()
    {
        Assert.Equal(32, ProtocolShareCrypto.Alphabet.Length);
        Assert.Equal(32, ProtocolShareCrypto.Alphabet.Distinct().Count());
        Assert.DoesNotContain('0', ProtocolShareCrypto.Alphabet);
        Assert.DoesNotContain('1', ProtocolShareCrypto.Alphabet);
        Assert.DoesNotContain('I', ProtocolShareCrypto.Alphabet);
        Assert.DoesNotContain('O', ProtocolShareCrypto.Alphabet);
    }

    [Fact]
    public void GenerateRandomString_HasRequestedLengthAndOnlyAlphabetChars()
    {
        var s = ProtocolShareCrypto.GenerateRandomString(10);
        Assert.Equal(10, s.Length);
        Assert.All(s, c => Assert.Contains(c, ProtocolShareCrypto.Alphabet));
        Assert.NotEqual(s, ProtocolShareCrypto.GenerateRandomString(10));
    }

    [Theory]
    [InlineData("k7m2q-9xp4t", "K7M2Q9XP4T")]
    [InlineData("  K7M2Q 9XP4T ", "K7M2Q9XP4T")]
    [InlineData("K7M2Q_9XP4T", "K7M2Q9XP4T")]
    public void NormalizeCode_AcceptsCaseAndSeparators(string input, string expected)
        => Assert.Equal(expected, ProtocolShareCrypto.NormalizeCode(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("K7M2Q9XP40")] // "0" is not allowed
    [InlineData("K7M2Q9XPIT")] // "I" is not allowed
    [InlineData("K7M2Q9XP4T!")]
    public void NormalizeCode_RejectsInvalidInput(string? input)
        => Assert.Null(ProtocolShareCrypto.NormalizeCode(input));

    [Fact]
    public void DeriveKeys_IsDeterministic_AndKeyDiffersFromVerifier()
    {
        var salt = new byte[16];
        var (k1, v1) = ProtocolShareCrypto.DeriveKeys("K7M2Q9XP4T", salt, 1000);
        var (k2, v2) = ProtocolShareCrypto.DeriveKeys("K7M2Q9XP4T", salt, 1000);
        var (k3, _) = ProtocolShareCrypto.DeriveKeys("K7M2Q9XP4U", salt, 1000);

        Assert.Equal(k1, k2);
        Assert.Equal(v1, v2);
        Assert.NotEqual(k1, v1); // The server gets the verifier and must not know the key
        Assert.NotEqual(k1, k3);
        Assert.Equal(32, k1.Length);
        Assert.Equal(32, v1.Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(65536)] // Exactly one chunk
    [InlineData(200_000)] // Several chunks
    public void EncryptDecrypt_RoundTrips(int size)
    {
        var plain = RandomNumberGenerator.GetBytes(size);
        var key = RandomNumberGenerator.GetBytes(32);

        var cipher = ProtocolShareCrypto.Encrypt(plain, key);

        Assert.Equal(plain, ProtocolShareCrypto.Decrypt(cipher, key));
    }

    [Fact]
    public void Decrypt_WithWrongKey_Throws()
    {
        var cipher = ProtocolShareCrypto.Encrypt([1, 2, 3, 4], RandomNumberGenerator.GetBytes(32));
        Assert.ThrowsAny<CryptographicException>(() => ProtocolShareCrypto.Decrypt(cipher, RandomNumberGenerator.GetBytes(32)));
    }
}
