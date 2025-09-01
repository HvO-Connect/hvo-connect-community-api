using HVO.Domain;
using HVO.Protocol;
using Newtonsoft.Json;
using QuestPDF.Fluent;

namespace API.Tests.HvoPrtocol;

public class UnitTestProtocolExport
{
    private readonly string _protocolValidJson = File.ReadAllText("../../../ApiValidator/Data/ProtocolValid.json");

    private readonly string _templateValidJson = File.ReadAllText("../../../ApiValidator/Data/TemplateValid.json");
    [Fact]
    public async Task TestExportProtocol()
    {
        try
        {
            // Arrange
            var templateModel = JsonConvert.DeserializeObject<TemplateModel>(_templateValidJson);
            var protocolModel = JsonConvert.DeserializeObject<ProtocolModel>(_protocolValidJson);

            // Act
            var result = HVO.Protocol.ProtocolExport.ExportProtocol(templateModel, protocolModel, "Werner Matthias Josef Lustig",
                ["DRK Böblingen", "DRK Holzgerlingen"]);

            // Assert
            Assert.NotNull(result);
            // Save the result to a file and compare it with the expected result
            const string filePath = "../../../artefacts/exported_protocol.pdf";
            var generatePdf = result.GeneratePdf();
            await File.WriteAllBytesAsync(filePath, generatePdf);

            var encryptedPDF = ProtocolExport.EncryptedPDF(result, "userPw", "ownerPw");
            const string encyptedFilePath = "../../../artefacts/encrypted_exported_protocol.pdf";
            await File.WriteAllBytesAsync(encyptedFilePath, encryptedPDF);


        }
        catch (Exception)
        {
            throw;
        }
    }
    [Fact]
    public async Task TestExportSignedProtocol()
    {
        // Arrange
        var templateModel = JsonConvert.DeserializeObject<TemplateModel>(_templateValidJson);
        var protocolModel = JsonConvert.DeserializeObject<ProtocolModel>(_protocolValidJson);

        //Save Certificate
        Environment.SetEnvironmentVariable("SIGN_CERT_PEM","\"-----BEGIN CERTIFICATE-----\\nMIIDQTCCAimgAwIBAgIUa9KJ+KlY1mGqeRTbm7LhmGmSis8wDQYJKoZIhvcNAQEL\\nBQAwSTETMBEGA1UEAwwKS2FpIFNjaG1pZDEYMBYGA1UECgwPSHZPLUNvbm5lY3Qg\\nR2JSMQswCQYDVQQLDAJJVDELMAkGA1UEBhMCREUwHhcNMjUwODA3MjE1NzExWhcN\\nMjYwODA3MjE1NzExWjBJMRMwEQYDVQQDDApLYWkgU2NobWlkMRgwFgYDVQQKDA9I\\ndk8tQ29ubmVjdCBHYlIxCzAJBgNVBAsMAklUMQswCQYDVQQGEwJERTCCASIwDQYJ\\nKoZIhvcNAQEBBQADggEPADCCAQoCggEBAJ6yr7ZDGM0lAuG9g3gKcBhM8Swk8K6P\\n1IpscEM8Grh5uwdMo4PJQFTmGc/taquTv7/UynKXcPLpxFvysT6inaiw/7+yghXM\\nQ7tJ3zAeP5XdO+BZRVE0+KCiIZdxTnCs91rA7TMZxxWkjxy0A/SXPvRIyoK+EeOp\\nrkatM+s1OK+jmtpjluyk+OniJeNQ7yNC2Myj1cQ80KW2VpVjroSBii9xaAvMNam5\\nsV2vJSc44z+YyIaRuA310JemW+y2Q2jHqjx5S+AxG0GEYtAaiwn3AtktyvoQ21Nz\\nbi91pundm+6/ElzJp/WL2M4ScAHEOluaZOfzsQHOTg0z4UT1KdxfpasCAwEAAaMh\\nMB8wHQYDVR0OBBYEFKHuoj8vE6gttwJCgMCOOwe9/ng4MA0GCSqGSIb3DQEBCwUA\\nA4IBAQA9tSQc73Rk8Zf6AYrWw/uNaet6vDXPSebvMzOEsk+aUWPchtoqCHfrTcHV\\n7lQcMSqVd/DecXmeulK0icBPVvJSpPm5T1SrsS7PnhLm8Ws1gcTZWKFBRioSbEpK\\nA5PPr2soRTz25jxVOhBNA/bWpdKhpH3rEJgK/R/i5f4MrCAGE4epyw/RZudUI9If\\nM61f1KSBuh/xeavkjxy5TYArP2pQkjUB3ZJeZ+uqCgnultZGR+3kVxRHY4sOg52k\\nyMAHsFlmPkH0+4iUjRwcTFtsoaBGq7AD6yK7ew34G0VvXlzcVQKtR9WEpsrI19Fx\\nWLIPrBY6Zi8RSyjoPutIU2VJCZgk\\n-----END CERTIFICATE-----\\n\"");
        Environment.SetEnvironmentVariable("SIGN_KEY_PEM", "-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQCesq+2QxjNJQLh\nvYN4CnAYTPEsJPCuj9SKbHBDPBq4ebsHTKODyUBU5hnP7Wqrk7+/1Mpyl3Dy6cRb\n8rE+op2osP+/soIVzEO7Sd8wHj+V3TvgWUVRNPigoiGXcU5wrPdawO0zGccVpI8c\ntAP0lz70SMqCvhHjqa5GrTPrNTivo5raY5bspPjp4iXjUO8jQtjMo9XEPNCltlaV\nY66EgYovcWgLzDWpubFdryUnOOM/mMiGkbgN9dCXplvstkNox6o8eUvgMRtBhGLQ\nGosJ9wLZLcr6ENtTc24vdabp3ZvuvxJcyaf1i9jOEnABxDpbmmTn87EBzk4NM+FE\n9SncX6WrAgMBAAECggEADeSz2F+IaNFQLsYiH9y+EoqN5KD5RzcFUvcKXwCAkFzr\n4Eg32n5AeQ5J/TeaSpodQ+STsrOKamHH1IrrNIIVDmMsiLJOjCz9UwS1GufTBkI/\njzURifn6uElpanI7fUbPQu039uzPTphBBTDHVd713noO7KJKO6WrwblBHdrjcxDa\n2TULytJyK0jiD0Hjk5fV8Zusf7CzT4wHBBV7pob8AUQ5fvshrZ2G/aoWkbtSevVg\ncrkkV2cdyQqblBdYT7NmEfUzdTfS3BaLktmJYQmRd9+ompeR9gw/vniUwy+reOE6\nEYuOYyF3d+IS7WHXvMFSYD3YgXnuI7MXp4oJmHW3CQKBgQDRLsWsJH4yKigoMYER\n7m3BIu4u8aBI7kpJMPY1u1Vd7BwUYrEAGfjo7MLxJKZwtyM8NE9XYXM+bXhYDdPe\nQCl/mt+ZYQ2/ZGlQUnkDLzLkl22RmRreE3lUtVLoCsTE+dc3p/Rv6Pb7J1yf4MJn\ndax/sfwMjiSJsNayrwhuujXwWQKBgQDCN14RVpvEX7Rl9llAqY8VgF11PCulCtJc\nOofadK5TBoewjDAKAKyFdbc1Pr7J+SZxeovFxyY5Xc7zFcqHSjqLCVOsAhqWeW6G\nPIb+oFcXkQ4Vt5pLnhGInM/x8rALpjB5PzZbYPv/Y8IGUgI+C7JHZDoitV36GShn\njtJgq0jlowKBgCXfzBag/OBkVaUBYZc3jlO72VhSk2zhCD48STftVUWOLH9cZyPX\nkAPMandy5VffMNgDuKHfmRgihfmbd1L0Vw8toXKJ6g1PRuouJI75CsPszv/fssem\nyv8VXY9586qeeeMv28gvbBiJRfIEpe5JlhQAy9wSGHd9t0HfAy3ZNU7xAoGBAMD2\nddXQMS9ozznHC2J9lRYN1c1XHR37pInR9YyNBW6kPEii4E/v33kyPfb/Alx12UZC\nNYEpnsa8d5N5gSHuFEBz4dgytuvudmuU06NE94MIse/N3dVnlZAgDVMchuDsG5k7\nvuwHbhiOqwXQkT3ILTdVU5WMkXSdblGFy2wUgnb1AoGAdyXxEXty631yRrEYnODG\nOTRLJrqdhY+fVweSsHpq2x3hTlHSXRwiFTsc1bRg7Ip4ovi+LJc7Iy21+VbLeWsR\ncHvOVKwdCe50Kcd0zQcYcaI8DUHbP5idE+nCjg7uzwiTWV5kESKVO9+YJiiOOaYG\ntNlNbAoUV6Pt8vzI7yWObi8=\n-----END PRIVATE KEY-----\n");
        // Act
        var result = HVO.Protocol.ProtocolSingExport.ExportSignedProtocol(templateModel, protocolModel, "Werner Matthias Josef Lustig",
            ["DRK Böblingen", "DRK Holzgerlingen"], "../../../artefacts/signed_exported_protocol.pdf");

        // Assert
        Assert.NotNull(result);
        // Save the result to a file and compare it with the expected result
        const string filePath = "../../../artefacts/signed_exported_protocol.pdf";
        var generatePdf = result;
        await File.WriteAllBytesAsync(filePath, generatePdf);

    }
}
