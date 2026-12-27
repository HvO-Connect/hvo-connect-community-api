using System.Globalization;
using System.Text;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;

namespace API.Controllers.CsvExport.Writer;

public sealed class VehicleTripStatisticWriter
{
    public GeneratedCsvFile Write(VehicleTripStatisticResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var builder = new StringBuilder();

        AppendSeparatorDirective(builder);
        AppendRow(builder, "Kennzahl", "Wert");
        AppendRow(builder, "Gruppe", result.GroupName);
        AppendRow(builder, "Fahrzeug", result.Fahrzeugkennung);
        AppendRow(builder, "Kennzeichen", result.Kennzeichen);
        AppendRow(builder, "Zeitraum von", FormatDateTimeOffset(result.StartTime));
        AppendRow(builder, "Zeitraum bis", FormatDateTimeOffset(result.EndTime));
        AppendRow(
            builder,
            "Aktueller km-Stand",
            result.CurrentOdometerKm?.ToString(CultureInfo.InvariantCulture) ?? "");
        AppendRow(
            builder,
            "Gesamt gefahrene km im Zeitraum",
            result.TotalKm.ToString(CultureInfo.InvariantCulture));
        AppendRow(
            builder,
            "Anzahl Fahrten",
            result.TripCount.ToString(CultureInfo.InvariantCulture));
        AppendRow(
            builder,
            "Ø km/Monat",
            result.AveragePerMonth.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")));

        AppendSectionBreak(builder);

        AppendRow(builder, "Nutzung von", "Nutzung bis", "Fahrer", "Beifahrer", "Zweck", "km Start", "km Ende", "Gefahrene km");

        foreach (var trip in result.Trips.OrderBy(t => t.UsageStart))
        {
            AppendRow(
                builder,
                FormatDateTime(trip.UsageStart),
                FormatDateTime(trip.UsageEnd),
                trip.DriverName,
                trip.CoDriverName ?? "",
                trip.Purpose,
                trip.StartKm.ToString(CultureInfo.InvariantCulture),
                trip.EndKm.ToString(CultureInfo.InvariantCulture),
                trip.DrivenKm.ToString(CultureInfo.InvariantCulture));
        }

        // UTF-16, because Excel recognizes it more reliably than UTF-8.
        var content = Encoding.Unicode.GetPreamble()
            .Concat(Encoding.Unicode.GetBytes(builder.ToString()))
            .ToArray();

        // One folder per group. The license plate in the file name prevents duplicates.
        return new GeneratedCsvFile(
            FileName: $"{BuildBasePath(result)}.csv",
            Content: content);
    }

    // Also used for the PDF, so that it is next to the CSV.
    internal static string BuildBasePath(VehicleTripStatisticResult result)
    {
        var groupFolder = SanitizeFileName(result.GroupName);
        var vehicleFileName = SanitizeFileName($"{result.Fahrzeugkennung} - {result.Kennzeichen}");

        return $"{groupFolder}/{vehicleFileName}_Fahrtenbuch";
    }

    private static void AppendRow(
        StringBuilder builder,
        params string?[] values)
    {
        builder.AppendLine(
            string.Join(
                ";",
                values.Select(EscapeCsvValue)));
    }

    private static void AppendSeparatorDirective(StringBuilder builder)
    {
        builder.AppendLine("sep=;");
    }

    private static void AppendSectionBreak(StringBuilder builder)
    {
        builder.AppendLine();
        builder.AppendLine();
    }

    private static string EscapeCsvValue(string? value)
    {
        value ??= string.Empty;

        if (StartsWithFormulaTrigger(value))
        {
            // Prevents that Excel runs the text as a formula.
            value = "'" + value;
        }

        if (value.Contains(';') ||
            value.Contains(',') ||
            value.Contains('"') ||
            value.Contains('\r') ||
            value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return value;
    }

    private static bool StartsWithFormulaTrigger(string value)
    {
        return value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r';
    }

    private static string FormatDateTimeOffset(DateTimeOffset value)
    {
        return value.ToString(
            "dd.MM.yyyy HH:mm",
            CultureInfo.GetCultureInfo("de-DE"));
    }

    // Trips are stored in local time without a time zone.
    private static string FormatDateTime(DateTime value)
    {
        return value.ToString(
            "dd.MM.yyyy HH:mm",
            CultureInfo.GetCultureInfo("de-DE"));
    }

    private static string SanitizeFileName(string value)
    {
        var invalidCharacters = Path.GetInvalidFileNameChars();

        return new string(
            value
                .Select(character =>
                    invalidCharacters.Contains(character)
                        ? '_'
                        : character)
                .ToArray());
    }
}
