using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace API.Helpers;

public static class OpenSearchCertificateCheck
{
    // Accepts a certificate only if our own CA issued it for the host in OpenSearchUrl.
    public static bool IsTrusted(X509Certificate? certificate, X509Chain? presentedChain, SslPolicyErrors errors, X509Certificate2 caCertificate, ILogger logger)
    {
        if (certificate is null)
        {
            logger.LogError("OpenSearch did not present a certificate.");
            return false;
        }

        if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
        {
            logger.LogError("The OpenSearch certificate does not contain the host name from OpenSearchUrl.");
            return false;
        }

        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(caCertificate);
        if (presentedChain is not null)
            chain.ChainPolicy.ExtraStore.AddRange(presentedChain.ChainPolicy.ExtraStore);

        using var leaf = X509CertificateLoader.LoadCertificate(certificate.Export(X509ContentType.Cert));
        if (chain.Build(leaf))
            return true;

        logger.LogError("The OpenSearch certificate is not valid for the CA in OpenSearchCaCertPath: {Reasons}",
            string.Join(", ", chain.ChainStatus.Select(status => status.Status)));
        return false;
    }
}
