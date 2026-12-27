using System.Security.Cryptography;
using System.Text.Json;
using API.Services.Sharing;
using Xunit;

namespace API.Tests.Sharing;

// The viewer (HvO-Connect-Share) has its own encryption in JavaScript. Both projects test with the same file, so a
// change on one side makes a test fail.
// The file is also in HvO-Connect-Share/tests/fixtures/interop-v1.json. If the format changes on purpose, create it
// again and copy it to both projects:
// HVO_WRITE_SHARE_FIXTURE=<path> dotnet test --filter WriteFixture
public class ShareInteropFixtureTests
{
    private const string WriteEnvVar = "HVO_WRITE_SHARE_FIXTURE";

    private sealed record Fixture(
        int Version,
        string Code,
        string Salt,
        int Iterations,
        string KeyHex,
        string Verifier,
        int PlaintextLength,
        string PlaintextSha256,
        string Ciphertext);

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private static byte[] Plaintext(int length)
    {
        // Always the same content, long enough for two chunks
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
            bytes[i] = (byte)((i * 31 + 7) % 256);
        return bytes;
    }

    [Fact]
    public void WriteFixture()
    {
        var path = Environment.GetEnvironmentVariable(WriteEnvVar);
        if (string.IsNullOrEmpty(path))
            return; // Only creates the file if the variable is set

        const string code = "K7M2QP9XR4";
        var salt = RandomNumberGenerator.GetBytes(ProtocolShareCrypto.SaltSize);
        const int iterations = 600_000;
        var plain = Plaintext(70_000);
        var (key, verifier) = ProtocolShareCrypto.DeriveKeys(code, salt, iterations);

        var fixture = new Fixture(1, code, Convert.ToBase64String(salt), iterations, Convert.ToHexString(key).ToLowerInvariant(),
            Convert.ToBase64String(verifier), plain.Length, Convert.ToHexString(SHA256.HashData(plain)).ToLowerInvariant(),
            Convert.ToBase64String(ProtocolShareCrypto.Encrypt(plain, key)));

        File.WriteAllText(path, JsonSerializer.Serialize(fixture, Json));
    }

    [Fact]
    public void CommittedFixture_MatchesTheServerImplementation()
    {
        var fixture = JsonSerializer.Deserialize<Fixture>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sharing", "interop-fixture.json")), Json)!;

        var salt = Convert.FromBase64String(fixture.Salt);
        var (key, verifier) = ProtocolShareCrypto.DeriveKeys(ProtocolShareCrypto.NormalizeCode(fixture.Code)!, salt, fixture.Iterations);

        Assert.Equal(fixture.KeyHex, Convert.ToHexString(key).ToLowerInvariant());
        Assert.Equal(fixture.Verifier, Convert.ToBase64String(verifier));

        var plain = ProtocolShareCrypto.Decrypt(Convert.FromBase64String(fixture.Ciphertext), key);
        Assert.Equal(fixture.PlaintextLength, plain.Length);
        Assert.Equal(fixture.PlaintextSha256, Convert.ToHexString(SHA256.HashData(plain)).ToLowerInvariant());
        Assert.Equal(Plaintext(fixture.PlaintextLength), plain);
    }
}
