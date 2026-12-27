using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using API.Helpers;
using Microsoft.Extensions.Logging;

namespace API.Tests.Search;

// Every test opens a real TLS connection to a local server called "opensearch".
public sealed class UnitTestOpenSearchCertificateCheck : IDisposable
{
    private const string HostName = "opensearch";
    private readonly X509Certificate2 _ownCa = CreateCa("Own CA");
    private readonly X509Certificate2 _foreignCa = CreateCa("Foreign CA");
    private readonly ListLogger _logger = new();

    public void Dispose()
    {
        _ownCa.Dispose();
        _foreignCa.Dispose();
    }

    [Fact]
    public async Task CertificateFromOwnCa_IsTrusted()
    {
        Assert.True(await Connect(CreateServerCertificate(_ownCa)));
        Assert.Empty(_logger.Messages);
    }

    [Fact]
    public async Task CertificateFromIntermediateOfOwnCa_IsTrusted()
    {
        using var intermediate = CreateCa("Intermediate", _ownCa);

        Assert.True(await Connect(CreateServerCertificate(intermediate), intermediate));
    }

    [Fact]
    public async Task CertificateFromForeignCa_IsRejected()
    {
        Assert.False(await Connect(CreateServerCertificate(_foreignCa)));
    }

    [Fact]
    public async Task ForeignCaWithTheNameOfOwnCa_IsRejected()
    {
        using var fakeCa = CreateCa("Own CA");

        Assert.False(await Connect(CreateServerCertificate(fakeCa), fakeCa));
    }

    [Fact]
    public async Task SelfSignedCertificate_IsRejected()
    {
        Assert.False(await Connect(CreateServerCertificate(issuer: null)));
    }

    [Fact]
    public async Task CertificateForOtherHost_IsRejected()
    {
        Assert.False(await Connect(CreateServerCertificate(_ownCa, "other-host")));
    }

    [Fact]
    public async Task ExpiredCertificate_IsRejected()
    {
        Assert.False(await Connect(CreateServerCertificate(_ownCa, validUntil: DateTimeOffset.UtcNow.AddHours(-1))));
    }

    [Fact]
    public async Task RejectedIssuer_IsExplainedInTheLog()
    {
        await Connect(CreateServerCertificate(_foreignCa));

        Assert.Contains("OpenSearchCaCertPath", Assert.Single(_logger.Messages));
    }

    [Fact]
    public async Task RejectedHostName_IsExplainedInTheLog()
    {
        await Connect(CreateServerCertificate(_ownCa, "other-host"));

        Assert.Contains("OpenSearchUrl", Assert.Single(_logger.Messages));
    }

    private async Task<bool> Connect(X509Certificate2 serverCertificate, params X509Certificate2[] intermediates)
    {
        using var certificate = serverCertificate;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        var connecting = client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
        using var server = await listener.AcceptTcpClientAsync();
        await connecting;

        await using var serverStream = new SslStream(server.GetStream());
        await using var clientStream = new SslStream(client.GetStream());
        var context = SslStreamCertificateContext.Create(certificate, new X509Certificate2Collection(intermediates), offline: true);
        var serverHandshake = serverStream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificateContext = context });

        var trusted = false;
        try
        {
            await clientStream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = HostName,
                RemoteCertificateValidationCallback = (_, remoteCertificate, chain, errors) =>
                    trusted = OpenSearchCertificateCheck.IsTrusted(remoteCertificate, chain, errors, _ownCa, _logger)
            });
        }
        catch (System.Security.Authentication.AuthenticationException)
        {
            Assert.False(trusted);
        }

        client.Close();
        await Record.ExceptionAsync(() => serverHandshake);
        return trusted;
    }

    private static X509Certificate2 CreateCa(string name, X509Certificate2? issuer = null)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        return Sign(request, key, issuer, DateTimeOffset.UtcNow.AddDays(20));
    }

    private static X509Certificate2 CreateServerCertificate(X509Certificate2? issuer, string hostName = HostName, DateTimeOffset? validUntil = null)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={hostName}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(hostName);
        request.CertificateExtensions.Add(names.Build());
        return Sign(request, key, issuer, validUntil ?? DateTimeOffset.UtcNow.AddDays(10));
    }

    private static X509Certificate2 Sign(CertificateRequest request, ECDsa key, X509Certificate2? issuer, DateTimeOffset validUntil)
    {
        var validFrom = DateTimeOffset.UtcNow.AddDays(-1);
        if (issuer is null)
            return request.CreateSelfSigned(validFrom, validUntil);

        var generator = X509SignatureGenerator.CreateForECDsa(issuer.GetECDsaPrivateKey()!);
        using var certificate = request.Create(issuer.SubjectName, generator, validFrom, validUntil, RandomNumberGenerator.GetBytes(8));
        return certificate.CopyWithPrivateKey(key);
    }

    private sealed class ListLogger : ILogger
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }
}
