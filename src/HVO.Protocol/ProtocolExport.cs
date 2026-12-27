using System.Globalization;
using HVO.Domain;
using HVO.Fields;
using QuestPDF;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Protocol;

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

        // English if there is no translation
        localizedString = resourceManager.GetString(identifier, new CultureInfo("en-us"));

        if (localizedString == null)
        {
            throw new InvalidOperationException("Fallback does not exist for " + identifier);
        }

        return localizedString;
    }

    // Largest size of the logo at the top right
    private const float LogoMaxWidthCm = 6f;
    private const float LogoMaxHeightCm = 2f;

    public static Document ExportProtocol(TemplateModel protocol, ProtocolModel protocolModel, string fullNameOfUser, string[] userGroups,
        PdfLogo? logo = null)
    {
        var cultureInfo = new CultureInfo(protocol.Language);
        var fieldClasses = GetAllFields.GetDynamicAllFieldClasses();
        Settings.License = LicenseType.Community;
        // The Docker image has no system fonts, so only the included font is used.
        Settings.UseSystemFonts = false;
        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2, Unit.Centimetre);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontSize(10));

                page.Header()
                    .Row(row =>
                    {
                        row.Spacing(15);

                        row.RelativeItem().Text(GetLocalizedString("PROTOCOL_ID", protocol.Language) + ":\n" +
                                                $"{protocolModel.Id}");
                        var protocolStateText = protocolModel.markAsDraft == true
                            ? GetLocalizedString("STATE_DRAFT", protocol.Language)
                            : protocolModel.State switch
                            {
                                ProtocolState.NotApproved => GetLocalizedString("STATE_NOT_APPROVED", protocol.Language),
                                ProtocolState.InApproval => GetLocalizedString("STATE_IN_APPROVAL", protocol.Language),
                                ProtocolState.Approved => GetLocalizedString("STATE_APPROVED", protocol.Language),
                                _ => GetLocalizedString("STATE_UNKNOWN", protocol.Language)
                            };

                        row.RelativeItem().Text(GetLocalizedString("PROTOCOL_STATE", protocol.Language) + "\n" + protocolStateText);
                        row.RelativeItem().Text(
                            $"{GetLocalizedString("PROTOCOL_DATE", protocol.Language)}: {protocolModel.date.ToString("d", cultureInfo)}\n" +
                            $"{GetLocalizedString("PROTOCOL_TIME", protocol.Language)}: {protocolModel.date.ToString("t", cultureInfo)}");

                        if (logo is not null)
                        {
                            row.AutoItem().AlignRight().Element(c => logo.Compose(c, LogoMaxWidthCm, LogoMaxHeightCm));
                        }
                    });

                if (protocolModel.markAsDraft == true)
                {
                    // Drawn as SVG, because rotated text is not centered on every page.
                    var watermarkText = GetLocalizedString("STATE_DRAFT", protocol.Language).ToUpper(cultureInfo);
                    page.Background()
                        .Width(PageSizes.A4.Width)
                        .Height(PageSizes.A4.Height)
                        .Svg(size =>
                        {
                            var cx = (size.Width / 2).ToString(CultureInfo.InvariantCulture);
                            var cy = (size.Height / 2).ToString(CultureInfo.InvariantCulture);
                            var w = size.Width.ToString(CultureInfo.InvariantCulture);
                            var h = size.Height.ToString(CultureInfo.InvariantCulture);
                            var escapedText = System.Security.SecurityElement.Escape(watermarkText);
                            return $"<svg xmlns='http://www.w3.org/2000/svg' width='{w}' height='{h}'>" +
                                   $"<text x='{cx}' y='{cy}' font-size='94' font-family='Lato' font-weight='bold' " +
                                   $"fill='#D2D2D2' text-anchor='middle' dominant-baseline='central' " +
                                   $"transform='rotate(-45 {cx} {cy})'>{escapedText}</text>" +
                                   "</svg>";
                        });
                }

                page.Content()
                    .Column(column =>
                    {
                        column.Item().PaddingTop((float)0.5, Unit.Centimetre);
                        column.Spacing(5);
                        column.Item().Text($"{protocol.Name} {string.Join("-", protocolModel.NameFieldOfProtocol ?? [])}")
                            .Bold().FontSize(18).FontColor(Colors.Black);
                        column.Item().Text(fullNameOfUser)
                            .SemiBold().FontSize(8).FontColor(Colors.Black);
                        column.Item().Text(string.Join(", ", userGroups))
                            .SemiBold().FontSize(6).FontColor(Colors.Black);
                        column.Item().PaddingTop((float)0.5, Unit.Centimetre);

                        var schema = protocol.Schema;
                        for (var i = 0; i < protocol.Schema.Count; i++)
                        {
                            // Skips categories without visible fields. The other categories keep their color.
                            if (AllFieldsHidden(schema[i], protocolModel.Schema[i]))
                            {
                                continue;
                            }

                            var categoryAccent = GetCategoryAccentColor(i);
                            var categoryBackground = GetCategoryBackgroundColor(i);

                            column.Item()
                                .PaddingTop((float)0.5, Unit.Centimetre)
                                .Column(categoryColumn =>
                                {
                                    categoryColumn.Item()
                                        .Background(categoryBackground)
                                        .BorderLeft(6)
                                        .BorderColor(categoryAccent)
                                        .PaddingVertical(6)
                                        .PaddingHorizontal(10)
                                        .Text(schema[i].Name)
                                        .SemiBold()
                                        .FontSize(15)
                                        .FontColor(Colors.Black);

                                    categoryColumn.Item().LineHorizontal(1);

                                    // Two fields per row, so that a page break is possible between them. Volume
                                    // fields use the full width.
                                    var elements = schema[i].Elements;

                                    Fields.Fields CreateField(int index)
                                    {
                                        var fieldClass = fieldClasses.First(fc =>
                                            string.Equals(fc.Name, elements[index].Type, StringComparison.OrdinalIgnoreCase));

                                        var field = (Fields.Fields)Activator.CreateInstance(
                                            fieldClass.Type,
                                            elements[index],
                                            protocolModel.Schema[i].Elements[index],
                                            false
                                        )!;

                                        field.Language = protocol.Language;
                                        return field;
                                    }

                                    for (var j = 0; j < elements.Count;)
                                    {
                                        var leftItem = CreateField(j);

                                        if (leftItem.PreferFullWidth)
                                        {
                                            categoryColumn.Item()
                                                .PaddingTop(5)
                                                .BorderLeft(3)
                                                .BorderColor(categoryAccent)
                                                .PaddingLeft(6)
                                                .ShowEntire()
                                                .Component(leftItem);

                                            j++;
                                            continue;
                                        }

                                        if (j + 1 >= elements.Count)
                                        {
                                            categoryColumn.Item()
                                                .PaddingTop(5)
                                                .BorderLeft(3)
                                                .BorderColor(categoryAccent)
                                                .PaddingLeft(6)
                                                .Row(row =>
                                            {
                                                row.Spacing(15);
                                                row.RelativeItem().ShowEntire().Component(leftItem);
                                                row.RelativeItem();
                                            });

                                            j++;
                                            continue;
                                        }

                                        var rightItem = CreateField(j + 1);

                                        if (rightItem.PreferFullWidth)
                                        {
                                            categoryColumn.Item()
                                                .PaddingTop(5)
                                                .BorderLeft(3)
                                                .BorderColor(categoryAccent)
                                                .PaddingLeft(6)
                                                .Row(row =>
                                            {
                                                row.Spacing(15);
                                                row.RelativeItem().ShowEntire().Component(leftItem);
                                                row.RelativeItem();
                                            });

                                            j++;
                                            continue;
                                        }

                                        categoryColumn.Item()
                                            .PaddingTop(5)
                                            .BorderLeft(3)
                                            .BorderColor(categoryAccent)
                                            .PaddingLeft(6)
                                            .Row(row =>
                                        {
                                            row.Spacing(15);
                                            row.RelativeItem().ShowEntire().Component(leftItem);
                                            row.RelativeItem().ShowEntire().Component(rightItem);
                                        });

                                        j += 2;
                                    }
                                });
                        }
                    });
                page.Footer()
                    .Row(row =>
                    {
                        row.RelativeItem().AlignCenter().Text(x =>
                        {
                            x.Span(GetLocalizedString("PROTOCOL_PAGE", protocol.Language));
                            x.Span(" ");
                            x.CurrentPageNumber();
                            x.Span(" / ");
                            x.TotalPages();
                        });

                        row.AutoItem()
                            .AlignRight()
                            .Text("HvO-Connect")
                            .FontSize(8)
                            .FontColor(Colors.Grey.Medium)
                            .Italic();
                    });
            });
        });
        return doc;
    }

    // False if the category has no fields or is missing in the protocol.
    public static bool AllFieldsHidden(Schema category, FilledSchema? filledCategory)
    {
        var count = category.Elements?.Count ?? 0;
        var filled = filledCategory?.Elements;
        if (count == 0 || filled is null || filled.Count < count)
        {
            return false;
        }

        for (var j = 0; j < count; j++)
        {
            if (filled[j]?.HiddenByRuleset != true)
            {
                return false;
            }
        }

        return true;
    }

    private static Color GetCategoryAccentColor(int index)
    {
        return Color.FromHex(GetCategoryHex(index, saturation: 0.42, lightness: 0.72));
    }

    private static Color GetCategoryBackgroundColor(int index)
    {
        return Color.FromHex(GetCategoryHex(index, saturation: 0.24, lightness: 0.94));
    }

    private static string GetCategoryHex(int index, double saturation, double lightness)
    {
        var hue = (index * 137.508) % 360.0;

        var variation = index % 5;
        saturation = Math.Clamp(saturation + (variation - 2) * 0.035, 0.0, 1.0);
        lightness = Math.Clamp(lightness + (variation - 2) * 0.02, 0.0, 1.0);

        return HslToHex(hue, saturation, lightness);
    }

    private static string HslToHex(double hue, double saturation, double lightness)
    {
        var c = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        var hPrime = hue / 60.0;
        var x = c * (1 - Math.Abs(hPrime % 2 - 1));

        double r1;
        double g1;
        double b1;

        if (hPrime < 1)
        {
            r1 = c;
            g1 = x;
            b1 = 0;
        }
        else if (hPrime < 2)
        {
            r1 = x;
            g1 = c;
            b1 = 0;
        }
        else if (hPrime < 3)
        {
            r1 = 0;
            g1 = c;
            b1 = x;
        }
        else if (hPrime < 4)
        {
            r1 = 0;
            g1 = x;
            b1 = c;
        }
        else if (hPrime < 5)
        {
            r1 = x;
            g1 = 0;
            b1 = c;
        }
        else
        {
            r1 = c;
            g1 = 0;
            b1 = x;
        }

        var m = lightness - c / 2;
        var r = (int)Math.Round((r1 + m) * 255);
        var g = (int)Math.Round((g1 + m) * 255);
        var b = (int)Math.Round((b1 + m) * 255);

        r = Math.Clamp(r, 0, 255);
        g = Math.Clamp(g, 0, 255);
        b = Math.Clamp(b, 0, 255);

        return $"#{r:X2}{g:X2}{b:X2}";
    }

    public static byte[] EncryptedPDF(Document document, string userPassword, string ownerPassword)
    {
        var tempInputPath = Path.GetTempFileName() + ".pdf";
        var tempOutputPath = Path.GetTempFileName() + ".pdf";

        try
        {
            var pdfBytes = document.GeneratePdf();
            File.WriteAllBytes(tempInputPath, pdfBytes);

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

            return File.ReadAllBytes(tempOutputPath);
        }
        finally
        {
            if (File.Exists(tempInputPath))
            {
                File.Delete(tempInputPath);
            }

            if (File.Exists(tempOutputPath))
            {
                File.Delete(tempOutputPath);
            }
        }
    }
}
