using System.IO.Compression;
using System.Text;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;
using API.Controllers.CsvExport.Writer;

namespace API.Tests.CsvExportTests;

public class VehicleTripStatisticPdfWriterTests
{
    private static VehicleTripStatisticResult CreateResult(int tripCount) => new()
    {
        GroupId = Guid.NewGuid(),
        GroupName = "Ortsverband Musterstadt",
        VehicleId = Guid.NewGuid(),
        Fahrzeugkennung = "RTW 1",
        Kennzeichen = "M-HV 112",
        CurrentOdometerKm = 10_000 + tripCount * 25,
        StartTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        EndTime = new DateTimeOffset(2026, 3, 31, 23, 59, 0, TimeSpan.Zero),
        TripCount = tripCount,
        TotalKm = tripCount * 25,
        AveragePerMonth = tripCount * 25 / 3.0,
        Trips = Enumerable.Range(0, tripCount)
            .Select(i => new ResolvedVehicleTrip
            {
                UsageStart = new DateTime(2026, 1, 1, 8, 0, 0).AddHours(i * 12),
                UsageEnd = new DateTime(2026, 1, 1, 9, 30, 0).AddHours(i * 12),
                DriverName = "Max Mustermann",
                CoDriverName = i % 2 == 0 ? "Erika Musterfrau" : null,
                Purpose = "Einsatzfahrt",
                StartKm = 10_000 + i * 25,
                EndKm = 10_025 + i * 25,
                DrivenKm = 25
            })
            .ToList()
    };

    [Fact]
    public void Write_ProducesPdfA3B_NextToCsvPath()
    {
        var result = CreateResult(tripCount: 60); // Several pages

        var pdf = new VehicleTripStatisticPdfWriter().Write(result);
        var csv = new VehicleTripStatisticWriter().Write(result);

        Assert.Equal(Path.ChangeExtension(csv.FileName, ".pdf"), pdf.FileName);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdf.Content, 0, 5));

        // The PDF/A mark is in the metadata.
        var raw = Encoding.Latin1.GetString(pdf.Content);
        Assert.Contains("pdfaid:part", raw, StringComparison.Ordinal);
        Assert.Matches("pdfaid:part(>|=\")3", raw);
        Assert.Matches("pdfaid:conformance(>|=\")B", raw);
    }

    [Theory]
    [InlineData(1000, 150)] // Wide logo
    [InlineData(400, 400)]  // Square logo
    public void Write_WithLogo_StaysPdfA3B(int width, int height)
    {
        var png = API.Services.Branding.PdfLogoImage.Process(API.Tests.Branding.UnitTestPdfLogoImage.Png(width, height));
        var logo = new HVO.Protocol.PdfLogo(png.Content!, png.Width, png.Height);

        var pdf = new VehicleTripStatisticPdfWriter().Write(CreateResult(tripCount: 60), logo);

        Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdf.Content, 0, 5));
        var raw = Encoding.Latin1.GetString(pdf.Content);
        Assert.Matches("pdfaid:part(>|=\")3", raw);
        Assert.Matches("pdfaid:conformance(>|=\")B", raw);
        Assert.Contains("/Image", raw, StringComparison.Ordinal);
        // To check the result by hand, ignored by Git
        File.WriteAllBytes($"../../../artefacts/vehicle_trip_logo_{width}x{height}.pdf", pdf.Content);
    }

    [Fact]
    public void Write_WithoutLogo_ContainsNoImage()
    {
        var raw = Encoding.Latin1.GetString(new VehicleTripStatisticPdfWriter().Write(CreateResult(tripCount: 3)).Content);

        Assert.DoesNotContain("/Subtype /Image", raw, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_HandlesVehicleWithoutTrips()
    {
        var pdf = new VehicleTripStatisticPdfWriter().Write(CreateResult(tripCount: 0));

        Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdf.Content, 0, 5));
    }

    [Fact]
    public void Archive_ContainsCsvAndPdfPerVehicle()
    {
        var result = CreateResult(tripCount: 3);
        var archive = new CsvArchiveWriter().WriteArchive(
        [
            new VehicleTripStatisticWriter().Write(result),
            new VehicleTripStatisticPdfWriter().Write(result)
        ]);

        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);

        Assert.Equal(
            [
                "Ortsverband Musterstadt/RTW 1 - M-HV 112_Fahrtenbuch.csv",
                "Ortsverband Musterstadt/RTW 1 - M-HV 112_Fahrtenbuch.pdf"
            ],
            zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
    }
}
