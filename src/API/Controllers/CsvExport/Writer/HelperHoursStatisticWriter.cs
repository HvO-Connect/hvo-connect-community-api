using System.Globalization;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;
using HVO.Domain;

namespace API.Controllers.CsvExport.Writer;

public sealed class HelperHoursStatisticWriter
{
    private static readonly CultureInfo GermanCulture = CultureInfo.GetCultureInfo("de-DE");

    public GeneratedCsvFile Write(
        HelperHoursStatisticResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var builder = new CsvDocument();
        var metadata = result.Metadata;

        builder.AppendRow("Kennzahl", "Wert");
        builder.AppendRow("Protokollvorlage", metadata.TemplateName);
        builder.AppendRow("Protokollvorlagen-ID", metadata.TemplateId);
        builder.AppendGroupNameRow(metadata.GroupName);
        builder.AppendRow("Zeitraum von", FormatDateTime(metadata.StartTime));
        builder.AppendRow("Zeitraum bis", FormatDateTime(metadata.EndTime));
        builder.AppendRow("Ausgewertetes Feld", result.FieldName);
        builder.AppendRow("Feld-ID", result.FieldId);
        builder.StartGroupSection();
        builder.AppendRow("Gesamtanzahl Protokolle", FormatCount(metadata.TotalProtocols));
        builder.AppendRow("Protokolle mit Feld", FormatCount(result.ProtocolsWithField));
        builder.AppendRow("Protokolle ohne Feld (Vorlagenversion)", FormatCount(result.ProtocolsWithoutField));
        builder.AppendRow("Protokolle mit Helfer-Einträgen", FormatCount(result.ProtocolsWithEntries));
        builder.AppendRow("Protokolle ohne Helfer-Einträge", FormatCount(result.ProtocolsWithoutEntries));
        builder.AppendRow("Helfer-Einträge (mitgezählt)", FormatCount(result.EntriesCounted));
        builder.AppendRow("Helfer-Einträge (nicht mitgezählt)", FormatCount(result.EntriesNotCounted));
        builder.AppendRow("Anzahl verschiedener Helfer", FormatCount(result.DistinctHelpers));

        builder.AppendSectionBreak();

        builder.AppendRow("Kennzahl", "Dauer (h:mm)", "Minuten", "Stunden");
        AppendHoursRow(builder, TotalHoursLabel, result.TotalMinutes);
        AppendHoursRow(builder, UnregisteredHoursLabel, result.UnregisteredMinutes);

        builder.AppendSectionBreak();

        builder.AppendRow("Helfer", "Art", "Einträge", "Dauer (h:mm)", "Stunden");

        foreach (var helper in result.PerHelper)
        {
            builder.AppendRow(
                helper.HelperName,
                helper.IsSystemUser ? "Nutzer im System" : "Eingetragener Name",
                FormatCount(helper.EntryCount),
                DurationStatisticWriter.FormatHoursMinutes(helper.Minutes),
                FormatNumber(helper.Minutes / 60m));
        }

        builder.AppendSectionBreak();

        builder.AppendRow("Protokolldatum", "Helfer", "Beginn", "Ende", "Dauer (h:mm)", "Stunden", "Hinweis");

        foreach (var entry in result.Entries)
        {
            builder.AppendRow(
                FormatDateTime(entry.ProtocolDate),
                entry.HelperName,
                entry.Start is null ? string.Empty : LocalDateTimeParser.FormatDateTime(entry.Start.Value),
                entry.End is null ? string.Empty : LocalDateTimeParser.FormatDateTime(entry.End.Value),
                DurationStatisticWriter.FormatHoursMinutes(entry.Minutes),
                FormatNumber(entry.Minutes / 60m),
                FormatStatus(entry.Status));
        }

        return builder.ToFile(
            $"{CsvDocument.SanitizeFileName(metadata.GroupName)}_" +
            $"Helferstunden_" +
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
            "Versionen gefunden. Es konnten daher keine Helferstunden berechnet werden.");

        return builder.ToFile(
            $"{CsvDocument.SanitizeFileName(bucket.GroupName)}_" +
            $"Helferstunden_" +
            $"{CsvDocument.SanitizeFileName(fieldId)}.csv");
    }

    // Summary of all groups. A helper in several groups is counted once.
    public static IReadOnlyList<string?[]> WriteAllGroupsSummary(IReadOnlyList<HelperHoursStatisticResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);

        var totalMinutes = results.Sum(r => r.TotalMinutes);
        var unregisteredMinutes = results.Sum(r => r.UnregisteredMinutes);
        var distinctHelpers = results
            .SelectMany(r => r.PerHelper)
            .Select(h => h.Key)
            .Distinct(StringComparer.Ordinal)
            .Count();

        return
        [
            ["Alle Gruppen zusammen", string.Empty],
            ["Helfer-Einträge (mitgezählt)", FormatCount(results.Sum(r => r.EntriesCounted))],
            ["Anzahl verschiedener Helfer", FormatCount(distinctHelpers)],
            [],
            ["Kennzahl", "Dauer (h:mm)", "Minuten", "Stunden"],
            HoursRow(TotalHoursLabel, totalMinutes),
            HoursRow(UnregisteredHoursLabel, unregisteredMinutes)
        ];
    }

    private const string TotalHoursLabel = "Helferstunden gesamt (alle Helfer zusammen)";
    private const string UnregisteredHoursLabel = "davon Helfer ohne Nutzerkonto im System (eingetragene Namen)";

    private static void AppendHoursRow(CsvDocument builder, string label, decimal minutes) =>
        builder.AppendRow(HoursRow(label, minutes));

    private static string?[] HoursRow(string label, decimal minutes) =>
    [
        label,
        DurationStatisticWriter.FormatHoursMinutes(minutes),
        FormatNumber(minutes),
        FormatNumber(minutes / 60m)
    ];

    private static string FormatStatus(HelperHoursEntryStatus status)
    {
        return status switch
        {
            HelperHoursEntryStatus.Counted => "Mitgezählt",
            HelperHoursEntryStatus.Incomplete => "Name, Beginn oder Ende fehlt - nicht mitgezählt",
            HelperHoursEntryStatus.InvalidTime => "Beginn oder Ende nicht lesbar - nicht mitgezählt",
            HelperHoursEntryStatus.EndBeforeStart => "Ende liegt vor Beginn - nicht mitgezählt",
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
        };
    }

    private static string FormatCount(int value) =>
        value.ToString(CultureInfo.InvariantCulture);

    private static string FormatNumber(decimal? value) =>
        value is null
            ? string.Empty
            : value.Value.ToString("0.##", GermanCulture);

    private static string FormatDateTime(DateTimeOffset value) =>
        value.ToString("dd.MM.yyyy HH:mm", GermanCulture);
}
