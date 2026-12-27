using System.Globalization;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;
using HVO.Protocol;
using QuestPDF;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace API.Controllers.CsvExport.Writer;

public sealed class VehicleTripStatisticPdfWriter
{
    private static readonly CultureInfo GermanCulture = CultureInfo.GetCultureInfo("de-DE");

    private static readonly DocumentSettings PdfSettings = new()
    {
        PDFA_Conformance = PDFA_Conformance.PDFA_3B
    };

    // Largest size of the logo at the top right
    private const float LogoMaxWidthCm = 8f;
    private const float LogoMaxHeightCm = 2f;

    static VehicleTripStatisticPdfWriter()
    {
        Settings.License = LicenseType.Community;
        Settings.UseSystemFonts = false;
    }

    public GeneratedCsvFile Write(VehicleTripStatisticResult result, PdfLogo? logo = null)
    {
        ArgumentNullException.ThrowIfNull(result);

        var content = Document
            .Create(container => container.Page(page => ComposePage(page, result, logo)))
            .WithMetadata(new DocumentMetadata
            {
                Title = $"Fahrtenbuch {result.Fahrzeugkennung} - {result.Kennzeichen}",
                Subject = $"{result.GroupName}, {FormatDateTimeOffset(result.StartTime)} - {FormatDateTimeOffset(result.EndTime)}",
                Creator = "HvO-Connect"
            })
            .WithSettings(PdfSettings)
            .GeneratePdf();

        return new GeneratedCsvFile(
            FileName: $"{VehicleTripStatisticWriter.BuildBasePath(result)}.pdf",
            Content: content);
    }

    private static void ComposePage(PageDescriptor page, VehicleTripStatisticResult result, PdfLogo? logo)
    {
        // Landscape, because the eight columns are too wide for portrait.
        page.Size(PageSizes.A4.Landscape());
        page.Margin(1.5f, Unit.Centimetre);
        page.PageColor(Colors.White);
        page.DefaultTextStyle(x => x.FontSize(9));

        var header = page.Header().PaddingBottom(10);
        var title = $"Fahrtenbuch {result.Fahrzeugkennung} - {result.Kennzeichen}";

        if (logo is null)
        {
            header.Text(title).Bold().FontSize(16);
        }
        else
        {
            header.Row(row =>
            {
                row.Spacing(15);
                row.RelativeItem().Text(title).Bold().FontSize(16);
                row.AutoItem().AlignRight().Element(c => logo.Compose(c, LogoMaxWidthCm, LogoMaxHeightCm));
            });
        }

        page.Content().Column(column =>
        {
            column.Spacing(15);
            column.Item().Element(container => ComposeSummary(container, result));
            column.Item().Element(container => ComposeTrips(container, result.Trips));
        });

        page.Footer().AlignRight().Text(text =>
        {
            text.DefaultTextStyle(x => x.FontSize(7).FontColor(Colors.Grey.Darken1));
            text.Span("Seite ");
            text.CurrentPageNumber();
            text.Span(" von ");
            text.TotalPages();
        });
    }

    private static void ComposeSummary(IContainer container, VehicleTripStatisticResult result)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(180);
                columns.RelativeColumn();
            });

            void Row(string label, string value)
            {
                table.Cell().PaddingVertical(2).Text(label).SemiBold();
                table.Cell().PaddingVertical(2).Text(value);
            }

            Row("Gruppe", result.GroupName);
            Row("Fahrzeug", result.Fahrzeugkennung);
            Row("Kennzeichen", result.Kennzeichen);
            Row("Zeitraum", $"{FormatDateTimeOffset(result.StartTime)} - {FormatDateTimeOffset(result.EndTime)}");
            Row("Aktueller km-Stand", result.CurrentOdometerKm?.ToString("N0", GermanCulture) ?? "-");
            Row("Gesamt gefahrene km im Zeitraum", result.TotalKm.ToString("N0", GermanCulture));
            Row("Anzahl Fahrten", result.TripCount.ToString(GermanCulture));
            Row("Ø km/Monat", result.AveragePerMonth.ToString("0.##", GermanCulture));
        });
    }

    private static void ComposeTrips(IContainer container, IReadOnlyList<ResolvedVehicleTrip> trips)
    {
        if (trips.Count == 0)
        {
            container.Text("Keine Fahrten im gewählten Zeitraum.").Italic();
            return;
        }

        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(90);
                columns.ConstantColumn(90);
                columns.RelativeColumn(2);
                columns.RelativeColumn(2);
                columns.RelativeColumn(3);
                columns.ConstantColumn(60);
                columns.ConstantColumn(60);
                columns.ConstantColumn(75);
            });

            // QuestPDF repeats the header on every page.
            table.Header(header =>
            {
                foreach (var title in new[] { "Nutzung von", "Nutzung bis", "Fahrer", "Beifahrer", "Zweck" })
                {
                    HeaderCell(header.Cell()).Text(title);
                }

                foreach (var title in new[] { "km Start", "km Ende", "Gefahrene km" })
                {
                    HeaderCell(header.Cell()).AlignRight().Text(title);
                }
            });

            foreach (var trip in trips.OrderBy(t => t.UsageStart))
            {
                BodyCell(table.Cell()).Text(FormatDateTime(trip.UsageStart));
                BodyCell(table.Cell()).Text(FormatDateTime(trip.UsageEnd));
                BodyCell(table.Cell()).Text(trip.DriverName);
                BodyCell(table.Cell()).Text(trip.CoDriverName ?? "");
                BodyCell(table.Cell()).Text(trip.Purpose);
                BodyCell(table.Cell()).AlignRight().Text(trip.StartKm.ToString(GermanCulture));
                BodyCell(table.Cell()).AlignRight().Text(trip.EndKm.ToString(GermanCulture));
                BodyCell(table.Cell()).AlignRight().Text(trip.DrivenKm.ToString(GermanCulture));
            }
        });
    }

    private static IContainer HeaderCell(IContainer container) =>
        container
            .Background(Colors.Grey.Lighten3)
            .BorderBottom(1)
            .BorderColor(Colors.Grey.Darken1)
            .Padding(4)
            .DefaultTextStyle(x => x.SemiBold());

    private static IContainer BodyCell(IContainer container) =>
        container
            .BorderBottom(0.5f)
            .BorderColor(Colors.Grey.Lighten2)
            .PaddingVertical(3)
            .PaddingHorizontal(4);

    private static string FormatDateTimeOffset(DateTimeOffset value) =>
        value.ToString("dd.MM.yyyy HH:mm", GermanCulture);

    private static string FormatDateTime(DateTime value) =>
        value.ToString("dd.MM.yyyy HH:mm", GermanCulture);
}
