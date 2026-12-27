using System.Globalization;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;
using HVO.Domain;

namespace API.Controllers.CsvExport.Writer;

public sealed class DurationStatisticWriter
{
    private static readonly CultureInfo GermanCulture = CultureInfo.GetCultureInfo("de-DE");

    public GeneratedCsvFile Write(
        DurationStatisticResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var builder = new CsvDocument();
        var metadata = result.Metadata;
        var statistics = result.Statistics;

        builder.AppendRow("Kennzahl", "Wert");
        builder.AppendRow("Protokollvorlage", metadata.TemplateName);
        builder.AppendRow("Protokollvorlagen-ID", metadata.TemplateId);
        builder.AppendGroupNameRow(metadata.GroupName);
        builder.AppendRow("Zeitraum von", FormatProtocolDate(metadata.StartTime));
        builder.AppendRow("Zeitraum bis", FormatProtocolDate(metadata.EndTime));
        builder.AppendRow("Uhrzeit Beginn aus", DescribeTimeSource(result.Begin));
        builder.AppendRow("Datum Beginn aus", DescribeDateSource(result.Begin.DateField));
        builder.AppendRow("Uhrzeit Ende aus", DescribeTimeSource(result.End));
        builder.AppendRow("Datum Ende aus", DescribeDateSource(result.End.DateField));
        builder.AppendRow(
            "Tageswechsel",
            result.SameDateSource
                ? "Gleiche Datumsquelle: Liegt die Uhrzeit des Endes vor der des Beginns, liegt das Ende am Folgetag."
                : "Verschiedene Datumsquellen: Werte wie eingetragen, Ende vor Beginn wird nicht mitgezählt.");
        builder.StartGroupSection();
        builder.AppendRow("Gesamtanzahl Protokolle", FormatCount(metadata.TotalProtocols));
        builder.AppendRow("Protokolle mitgezählt", FormatCount(result.ProtocolsCounted));
        builder.AppendRow("davon mit Ende am Folgetag", FormatCount(result.ProtocolsWithEndOnNextDay));
        builder.AppendRow("Protokolle ohne Feld (Vorlagenversion)", FormatCount(result.ProtocolsWithoutField));
        builder.AppendRow("Protokolle mit fehlendem Wert", FormatCount(result.ProtocolsWithMissingValue));
        builder.AppendRow("Protokolle mit ungültigem Wert", FormatCount(result.ProtocolsWithInvalidValue));
        builder.AppendRow("Protokolle mit Ende vor Beginn", FormatCount(result.ProtocolsWithEndBeforeBegin));

        builder.AppendSectionBreak();

        builder.AppendRow("Bezugsgröße", statistics.Subject);
        builder.AppendRow("Kennzahl", "Dauer (h:mm)", "Minuten", "Stunden");
        AppendDurationRow(builder, "Summe (alle Protokolle zusammen)", statistics.Sum);
        AppendDurationRow(builder, "Minimum", statistics.Minimum);
        AppendDurationRow(builder, "Maximum", statistics.Maximum);
        AppendDurationRow(builder, "Durchschnitt", statistics.Average);
        AppendDurationRow(builder, "Median", statistics.Median);

        builder.AppendSectionBreak();

        builder.AppendRow("Protokolldatum", "Beginn", "Ende", "Dauer (h:mm)", "Minuten", "Hinweis");

        foreach (var entry in result.Entries)
        {
            builder.AppendRow(
                FormatProtocolDate(entry.ProtocolDate),
                entry.Begin is null ? string.Empty : LocalDateTimeParser.FormatDateTime(entry.Begin.Value),
                entry.End is null ? string.Empty : LocalDateTimeParser.FormatDateTime(entry.End.Value),
                FormatHoursMinutes(entry.Minutes),
                FormatNumber(entry.Minutes),
                FormatNote(entry));
        }

        return builder.ToFile(
            $"{CsvDocument.SanitizeFileName(metadata.GroupName)}_" +
            $"Zeitspanne_" +
            $"{CsvDocument.SanitizeFileName(DescribeTimeSource(result.Begin))}_bis_" +
            $"{CsvDocument.SanitizeFileName(DescribeTimeSource(result.End))}.csv");
    }

    // Placeholder file for a group whose templates do not contain the field.
    public GeneratedCsvFile WriteFieldNotFound(
        ProtocolGroupBucket bucket,
        string message,
        DateTimeOffset startTime,
        DateTimeOffset endTime)
    {
        ArgumentNullException.ThrowIfNull(bucket);

        var builder = new CsvDocument();

        builder.AppendRow("Kennzahl", "Wert");
        builder.AppendRow("Protokollvorlage", bucket.TemplateName);
        builder.AppendRow("Protokollvorlagen-ID", bucket.TemplateId);
        builder.AppendGroupNameRow(bucket.GroupName);
        builder.AppendRow("Zeitraum von", FormatProtocolDate(startTime));
        builder.AppendRow("Zeitraum bis", FormatProtocolDate(endTime));

        builder.AppendSectionBreak();

        builder.StartGroupSection();
        builder.AppendRow("Hinweis", $"{message} Es konnte daher keine Zeitspanne berechnet werden.");

        return builder.ToFile(
            $"{CsvDocument.SanitizeFileName(bucket.GroupName)}_Zeitspanne.csv");
    }

    internal static string DescribeTimeSource(DurationPointDefinition point)
    {
        return point.TimeField.FieldType switch
        {
            "StatusTimes" => $"{point.TimeField.DisplayName} ({FormatStatus(point.TimeStatus)})",
            "AlarmAutofill" => $"{point.TimeField.DisplayName} (Alarmzeit)",
            _ => point.TimeField.DisplayName
        };
    }

    private static string DescribeDateSource(ResolvedFieldDefinition field)
    {
        return field.FieldType switch
        {
            "StatusTimes" => $"{field.DisplayName} (Datum)",
            "AlarmAutofill" => $"{field.DisplayName} (Datum der Alarmzeit)",
            _ => field.DisplayName
        };
    }

    private static string FormatStatus(string? status)
    {
        return status switch
        {
            "Status3" => "Status 3",
            "Status4" => "Status 4",
            "Status7" => "Status 7",
            "Status8" => "Status 8",
            _ => status ?? string.Empty
        };
    }

    private static string FormatNote(DurationProtocolEntry entry)
    {
        return entry.Status switch
        {
            DurationEntryStatus.Counted => entry.EndMovedToNextDay
                ? "Mitgezählt - Ende am Folgetag"
                : "Mitgezählt",
            DurationEntryStatus.EndBeforeBegin => "Ende liegt vor Beginn - nicht mitgezählt",
            _ => string.Join(", ", entry.Issues.Select(FormatIssue)) + " - nicht mitgezählt"
        };
    }

    private static string FormatIssue(DurationIssue issue)
    {
        var part = issue.Part switch
        {
            DurationPart.BeginTime => "Uhrzeit Beginn",
            DurationPart.BeginDate => "Datum Beginn",
            DurationPart.EndTime => "Uhrzeit Ende",
            DurationPart.EndDate => "Datum Ende",
            _ => throw new ArgumentOutOfRangeException(nameof(issue), issue.Part, null)
        };

        return issue.Reason switch
        {
            DurationEntryStatus.FieldMissing => $"{part}: Feld in dieser Vorlagenversion nicht vorhanden",
            DurationEntryStatus.ValueMissing => $"{part} fehlt",
            DurationEntryStatus.InvalidValue => $"{part} ungültig",
            _ => part
        };
    }

    private static void AppendDurationRow(
        CsvDocument builder,
        string label,
        decimal? minutes)
    {
        builder.AppendRow(
            label,
            FormatHoursMinutes(minutes),
            FormatNumber(minutes),
            FormatNumber(minutes / 60m));
    }

    // Hours over 24 are not converted to days, for example "125:05".
    internal static string FormatHoursMinutes(decimal? minutes)
    {
        if (minutes is null)
        {
            return string.Empty;
        }

        var totalMinutes = (long)System.Math.Round(minutes.Value, MidpointRounding.AwayFromZero);
        return $"{totalMinutes / 60}:{totalMinutes % 60:00}";
    }

    private static string FormatNumber(decimal? value) =>
        value is null
            ? string.Empty
            : value.Value.ToString("0.##", GermanCulture);

    private static string FormatCount(int value) =>
        value.ToString(CultureInfo.InvariantCulture);

    private static string FormatProtocolDate(DateTimeOffset value) =>
        value.ToString("dd.MM.yyyy HH:mm", GermanCulture);
}
