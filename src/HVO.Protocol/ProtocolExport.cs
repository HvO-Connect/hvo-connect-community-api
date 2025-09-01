using System.Globalization;
using HVO.Domain;
using HVO.Fields;
using PdfSharp.Pdf.Signatures;

namespace HVO.Protocol;

using QuestPDF;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

using PdfSharp.Pdf;
using PdfSharp.Drawing;
using PdfSharp.Pdf.Signatures;
using System.Security.Cryptography.X509Certificates;

public class ProtocolExport
{
    private static string GetLocalizedString(string identifier, string languageCode)
    {
        var resourceManager = Protocol.ResourceManager;
        languageCode = languageCode.ToLower();
        var cultureInfo = new CultureInfo(languageCode);
        var localizedString =
            resourceManager.GetString(identifier, cultureInfo);
        if (localizedString != null)
        {
            return localizedString;
        }

        // English as fallback
        localizedString = resourceManager.GetString(identifier, new CultureInfo("en-us"));

        if (localizedString == null)
        {
            throw new InvalidOperationException("Fallback does not exist for " + identifier);
        }

        return localizedString;
    }

    public static Document ExportProtocol(TemplateModel protocol, ProtocolModel protocolModel, string fullNameOfUser, string[] userGroups)
    {
        var cultureInfo = new CultureInfo(protocol.Language);
        var fieldClasses = GetAllFields.GetDynamicAllFieldClasses();
        Settings.License = LicenseType.Community;
        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2, Unit.Centimetre);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontSize(10));

                page.Header()
                    .Grid(grid =>
                    {
                        grid.VerticalSpacing(15);
                        grid.Columns(3);

                        grid.Item().Text(GetLocalizedString("PROTOCOL_ID", protocol.Language) + ":\n" +
                                         $"{protocolModel.Id}");
                        //inline translation of the protocol state enum
                        grid.Item().Text(GetLocalizedString("PROTOCOL_STATE", protocol.Language) + "\n" +
                                         $"{protocolModel.State switch
                                         {
                                             ProtocolState.NotApproved => GetLocalizedString("STATE_NOT_APPROVED", protocol.Language),
                                             ProtocolState.InApproval => GetLocalizedString("STATE_IN_APPROVAL", protocol.Language),
                                             ProtocolState.Approved => GetLocalizedString("STATE_APPROVED", protocol.Language),
                                             _ => GetLocalizedString("STATE_UNKNOWN", protocol.Language)
                                         }}");
                        grid.Item().Text(
                            $"{GetLocalizedString("PROTOCOL_DATE", protocol.Language)}: {protocolModel.date.ToString("d", cultureInfo)}\n" +
                            $"{GetLocalizedString("PROTOCOL_TIME", protocol.Language)}: {protocolModel.date.ToString("t", cultureInfo)}");
                    });

                page.Content()
                    .Column(column =>
                    {
                        column.Item().PaddingTop((float)0.5, Unit.Centimetre);
                        column.Spacing(5);
                        column.Item().Text(string.Join("-", protocolModel.NameFieldOfProtocol ?? []))
                            .Bold().FontSize(20).FontColor(Colors.Black);
                        column.Item().Text(protocol.Name)
                            .SemiBold().FontSize(14).FontColor(Colors.Black);
                        column.Item().Text(fullNameOfUser)
                            .SemiBold().FontSize(8).FontColor(Colors.Black);
                        column.Item().Text(string.Join(", ", userGroups))
                            .SemiBold().FontSize(6).FontColor(Colors.Black);
                        column.Item().Text(protocol.Description);
                        column.Item().PaddingTop((float)0.5, Unit.Centimetre);

                        var schema = protocol.Schema;
                        for (var i = 0; i < protocol.Schema.Count; i++)
                        {
                            column.Item().PaddingTop((float)0.5, Unit.Centimetre);
                            column.Item().Text(schema[i].Name).SemiBold().FontSize(15);
                            column.Item().LineHorizontal(1);

                            column.Item().Row(row =>
                            {
                                row.RelativeItem().Grid(grid =>
                                {
                                    /*table.ColumnsDefinition(columns =>
                                    {
                                        columns.RelativeColumn();
                                        columns.RelativeColumn();
                                    });*/
                                    grid.VerticalSpacing(15);
                                    grid.HorizontalSpacing(15);
                                    grid.Columns(2);

                                    var elements = schema[i].Elements;
                                    for (var j = 0; j < elements.Count; j++)
                                    {
                                        // suche nach dem element in den fieldClasses
                                        var fieldClass = fieldClasses.First(fieldClass =>
                                            string.Equals(fieldClass.Name, elements[j].Type,
                                                StringComparison.OrdinalIgnoreCase));

                                        var gridItem = (Fields.Fields)Activator.CreateInstance(fieldClass.Type,
                                            elements[j], protocolModel.Schema[i].Elements[j], false)!;
                                        grid.Item().Component(gridItem);
                                    }
                                });
                            });
                        }
                    });
                page.Footer()
                    .AlignCenter()
                    .Text(x =>
                    {
                        x.Span(GetLocalizedString("PROTOCOL_PAGE", protocol.Language));
                        x.Span(" ");
                        x.CurrentPageNumber();
                        x.Span(" / ");
                        x.TotalPages();
                    });
            });
        });
        doc.WithSettings(new DocumentSettings { PdfA = true, });
        return doc;
    }

    public static byte[] EncryptedPDF(Document document, string userPassword, string ownerPassword)
    {
        // Temporäre Dateien für Verarbeitung
        var tempInputPath = Path.GetTempFileName() + ".pdf";
        var tempOutputPath = Path.GetTempFileName() + ".pdf";

        try
        {
            // Document zu PDF generieren und in temporäre Datei speichern
            var pdfBytes = document.GeneratePdf();
            File.WriteAllBytes(tempInputPath, pdfBytes);

            // PDF verschlüsseln
            DocumentOperation
                .LoadFile(tempInputPath)
                .Encrypt(new DocumentOperation.Encryption256Bit
                {
                    UserPassword = userPassword,
                    OwnerPassword = ownerPassword,
                    AllowPrinting = true,
                    AllowContentExtraction = false,
                    AllowFillingForms = true,
                    AllowAssembly = false,
                    AllowAnnotation = true,
                    EncryptMetadata = true
                })
                .Save(tempOutputPath);

            // Verschlüsselte PDF als Byte-Array zurückgeben
            return File.ReadAllBytes(tempOutputPath);
        }
        finally
        {
            // Temporäre Dateien aufräumen
            if (File.Exists(tempInputPath))
                File.Delete(tempInputPath);
            if (File.Exists(tempOutputPath))
                File.Delete(tempOutputPath);
        }
    }
}
