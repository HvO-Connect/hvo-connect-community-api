using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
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
            var templateModel = JsonConvert.DeserializeObject<TemplateModel>(_templateValidJson);
            var protocolModel = JsonConvert.DeserializeObject<ProtocolModel>(_protocolValidJson);

            var result = HVO.Protocol.ProtocolExport.ExportProtocol(templateModel, protocolModel, "Max Mustermann",
                ["Ortsverein A", "Ortsverein B"]);

            Assert.NotNull(result);
            const string filePath = "../../../artefacts/exported_protocol.pdf";
            var generatePdf = result.GeneratePdf();
            await File.WriteAllBytesAsync(filePath, generatePdf);

            var encryptedPDF = ProtocolExport.EncryptedPDF(result, "userPw", "ownerPw");
            const string encyptedFilePath = "../../../artefacts/encrypted_exported_protocol.pdf";
            await File.WriteAllBytesAsync(encyptedFilePath, encryptedPDF);


        }
        catch (Exception)
        {
            throw; // TODO: handle the exception
        }
    }
    [Fact]
    public async Task TestExportSignedProtocol()
    {
        var templateModel = JsonConvert.DeserializeObject<TemplateModel>(_templateValidJson);
        var protocolModel = JsonConvert.DeserializeObject<ProtocolModel>(_protocolValidJson);

        CreateTestCertificate();
        var result = HVO.Protocol.ProtocolSingExport.ExportSignedProtocol(templateModel, protocolModel, "Max Mustermann",
            ["Ortsverein A", "Ortsverein B"], "../../../artefacts/signed_exported_protocol.pdf");

        Assert.NotNull(result);
        const string filePath = "../../../artefacts/signed_exported_protocol.pdf";
        var generatePdf = result;
        await File.WriteAllBytesAsync(filePath, generatePdf);

    }

    // A new certificate for every run, so that no private key is stored in the repository.
    private static void CreateTestCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        File.Delete(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sign_cert.pfx"));
        Environment.SetEnvironmentVariable("SIGN_CERT_PEM", certificate.ExportCertificatePem());
        Environment.SetEnvironmentVariable("SIGN_KEY_PEM", key.ExportPkcs8PrivateKeyPem());
    }

    private static Schema Category(int fieldCount) => new()
    {
        Name = "Kategorie",
        Elements = Enumerable.Range(0, fieldCount).Select(i => new Element { ID = $"f{i}", Type = "Text" }).ToList()
    };

    private static FilledSchema Filled(params bool?[] hidden) => new()
    {
        Elements = hidden.Select((h, i) => new FilledElements { ID = $"f{i}", HiddenByRuleset = h }).ToList()
    };

    [Fact]
    public void AllFieldsHidden_OnlyWhenEveryFieldIsHidden()
    {
        Assert.True(ProtocolExport.AllFieldsHidden(Category(2), Filled(true, true)));
        Assert.False(ProtocolExport.AllFieldsHidden(Category(2), Filled(true, false)));
        Assert.False(ProtocolExport.AllFieldsHidden(Category(2), Filled(true, null))); // Old protocols without this value
    }

    [Fact]
    public void AllFieldsHidden_InDoubt_TheCategoryIsPrinted()
    {
        Assert.False(ProtocolExport.AllFieldsHidden(Category(0), Filled())); // Category without fields
        Assert.False(ProtocolExport.AllFieldsHidden(Category(2), Filled(true))); // The protocol does not match the template
        Assert.False(ProtocolExport.AllFieldsHidden(Category(1), null));
        Assert.False(ProtocolExport.AllFieldsHidden(Category(1), new FilledSchema { Elements = null! }));
    }

    [Fact]
    public async Task TestExportProtocol_SkipsCategoryWithOnlyHiddenFields()
    {
        var templateModel = JsonConvert.DeserializeObject<TemplateModel>(_templateValidJson);
        var protocolModel = JsonConvert.DeserializeObject<ProtocolModel>(_protocolValidJson);
        foreach (var element in protocolModel.Schema[0].Elements)
            element.HiddenByRuleset = true;

        var pdf = ProtocolExport.ExportProtocol(templateModel, protocolModel, "Max Mustermann",
            ["Ortsverein A", "Ortsverein B"]).GeneratePdf();

        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
        // To check the result by hand, ignored by Git. "Daten1" is missing, all other categories keep their color.
        await File.WriteAllBytesAsync("../../../artefacts/exported_protocol_logo_hidden_category.pdf", pdf);
    }

    [Theory]
    [InlineData("wide", 1000, 150)]
    [InlineData("square", 400, 400)]
    [InlineData("tall", 200, 600)]
    public async Task TestExportProtocolWithLogo(string name, int width, int height)
    {
        var templateModel = JsonConvert.DeserializeObject<TemplateModel>(_templateValidJson);
        var protocolModel = JsonConvert.DeserializeObject<ProtocolModel>(_protocolValidJson);
        var png = API.Services.Branding.PdfLogoImage.Process(API.Tests.Branding.UnitTestPdfLogoImage.Png(width, height));
        var logo = new PdfLogo(png.Content!, png.Width, png.Height);

        var result = ProtocolExport.ExportProtocol(templateModel, protocolModel, "Max Mustermann",
            ["Ortsverein A", "Ortsverein B"], logo);

        var pdf = result.GeneratePdf();
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
        // To check the result by hand, ignored by Git
        await File.WriteAllBytesAsync($"../../../artefacts/exported_protocol_logo_{name}.pdf", pdf);
    }
}
