using System.Globalization;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;

namespace API.Controllers.CsvExport.Writer;

public sealed class FieldSumStatisticWriter
{
    private static readonly CultureInfo GermanCulture = CultureInfo.GetCultureInfo("de-DE");

    public GeneratedCsvFile Write(
        FieldSumStatisticResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var builder = new CsvDocument();
        var metadata = result.Metadata;
        var statistics = result.Statistics;

        builder.AppendRow("Kennzahl", "Wert");
        builder.AppendRow("Protokollvorlage", metadata.TemplateName);
        builder.AppendRow("Protokollvorlagen-ID", metadata.TemplateId);
        builder.AppendGroupNameRow(metadata.GroupName);
        builder.AppendRow("Zeitraum von", FormatDateTime(metadata.StartTime));
        builder.AppendRow("Zeitraum bis", FormatDateTime(metadata.EndTime));
        builder.AppendRow("Summiertes Feld", result.FieldName);
        builder.AppendRow("Feld-ID", result.FieldId);
        builder.AppendRow("Feldtyp", result.FieldType);
        builder.StartGroupSection();
        builder.AppendRow("Gesamtanzahl Protokolle", FormatCount(metadata.TotalProtocols));
        builder.AppendRow("Protokolle mit Feld", FormatCount(result.ProtocolsWithField));
        builder.AppendRow("Protokolle ohne Feld", FormatCount(result.ProtocolsWithoutField));
        builder.AppendRow("Protokolle mit Zahlenwert (mitgezählt)", FormatCount(result.ProtocolsWithNumber));
        builder.AppendRow("Protokolle ohne Wert", FormatCount(result.ProtocolsWithoutValue));
        builder.AppendRow("Protokolle mit ungültigem Wert (kein Zahlenwert)", FormatCount(result.ProtocolsWithInvalidValue));

        builder.AppendSectionBreak();

        builder.AppendRow("Bezugsgröße", statistics.Subject);
        builder.AppendRow("Summe (alle Protokolle zusammen)", FormatExact(statistics.Sum));
        builder.AppendRow("Minimum", FormatExact(statistics.Minimum));
        builder.AppendRow("Maximum", FormatExact(statistics.Maximum));
        builder.AppendRow("Durchschnitt", FormatRounded(statistics.Average));
        builder.AppendRow("Median", FormatRounded(statistics.Median));

        builder.AppendSectionBreak();

        builder.AppendRow("Protokolldatum", "Eingetragener Wert", "Gezählter Wert", "Hinweis");

        foreach (var entry in result.Entries)
        {
            builder.AppendRow(
                FormatDateTime(entry.ProtocolDate),
                entry.RawValue,
                FormatExact(entry.NumericValue),
                FormatStatus(entry.Status));
        }

        return builder.ToFile(
            $"{CsvDocument.SanitizeFileName(metadata.GroupName)}_" +
            $"Summe_" +
            $"{CsvDocument.SanitizeFileName(result.FieldName)}.csv");
    }

    // Placeholder file for a group whose templates do not have the field.
    public GeneratedCsvFile WriteFieldNotFound(
        ProtocolGroupBucket bucket,
        string fieldId,
        DateTimeOffset startTime,
        DateTimeOffset endTime)
    {
        ArgumentNullException.ThrowIfNull(bucket);

        var builder = new CsvDocument();

        builder.AppendRow("Kennzahl", "Wert");
        builder.AppendRow("Protokollvorlage", bucket.TemplateName);
        builder.AppendRow("Protokollvorlagen-ID", bucket.TemplateId);
        builder.AppendGroupNameRow(bucket.GroupName);
        builder.AppendRow("Zeitraum von", FormatDateTime(startTime));
        builder.AppendRow("Zeitraum bis", FormatDateTime(endTime));
        builder.AppendRow("Feld-ID", fieldId);

        builder.AppendSectionBreak();

        builder.StartGroupSection();
        builder.AppendRow(
            "Hinweis",
            $"Das Feld mit der ID '{fieldId}' wurde in keiner der von dieser " +
            "Gruppe im gewählten Zeitraum verwendeten Protokollvorlagen-" +
            "Versionen gefunden. Es konnte daher keine Summe berechnet werden.");

        return builder.ToFile(
            $"{CsvDocument.SanitizeFileName(bucket.GroupName)}_" +
            $"Summe_" +
            $"{CsvDocument.SanitizeFileName(fieldId)}.csv");
    }

    private static string FormatStatus(FieldSumEntryStatus status)
    {
        return status switch
        {
            FieldSumEntryStatus.Counted => "Mitgezählt",
            FieldSumEntryStatus.Empty => "Kein Wert eingetragen - nicht mitgezählt",
            FieldSumEntryStatus.NotANumber => "Kein Zahlenwert - nicht mitgezählt",
            FieldSumEntryStatus.FieldMissing => "Feld in dieser Vorlagenversion nicht vorhanden - nicht mitgezählt",
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
        };
    }

    private static string FormatCount(int value) =>
        value.ToString(CultureInfo.InvariantCulture);

    // Not rounded, because the values come directly from the users.
    private static string FormatExact(decimal? value) =>
        value is null
            ? string.Empty
            : value.Value.ToString("0.############################", GermanCulture);

    private static string FormatRounded(decimal? value) =>
        value is null
            ? string.Empty
            : value.Value.ToString("0.##", GermanCulture);

    private static string FormatDateTime(
        DateTimeOffset value)
    {
        return value.ToString(
            "dd.MM.yyyy HH:mm",
            GermanCulture);
    }
}
