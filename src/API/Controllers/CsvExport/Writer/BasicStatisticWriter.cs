using System.Globalization;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;
namespace API.Controllers.CsvExport.Writer;

public sealed class BasicStatisticWriter
{
    public GeneratedCsvFile Write(BasicStatisticResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var metadata = result.Metadata;
        var builder = new CsvDocument();

        builder.AppendRow("Kennzahl", "Wert");
        builder.AppendRow("Protokollvorlage", metadata.TemplateName);
        builder.AppendRow("Protokollvorlagen-ID", metadata.TemplateId);
        builder.AppendGroupNameRow(metadata.GroupName);
        builder.AppendRow("Zeitraum von", FormatDateTime(metadata.StartTime));
        builder.AppendRow("Zeitraum bis", FormatDateTime(metadata.EndTime));
        builder.StartGroupSection();
        builder.AppendRow(
            "Gesamtanzahl Protokolle",
            metadata.TotalProtocols.ToString(
                CultureInfo.InvariantCulture));
        builder.AppendRow(
            "Davon nicht genehmigt",
            metadata.NotApprovedCount.ToString(
                CultureInfo.InvariantCulture));
        builder.AppendRow(
            "Davon in Genehmigung",
            metadata.InApprovalCount.ToString(
                CultureInfo.InvariantCulture));
        builder.AppendRow(
            "Davon genehmigt",
            metadata.ApprovedCount.ToString(
                CultureInfo.InvariantCulture));
        builder.AppendRow(
            "Erstes Protokoll",
            FormatNullableDateTime(
                metadata.FirstProtocolDate));
        builder.AppendRow(
            "Letztes Protokoll",
            FormatNullableDateTime(
                metadata.LastProtocolDate));

        builder.AppendSectionBreak();

        builder.AppendRow("Wochentag", "Anzahl");

        foreach (var entry in result.ProtocolsByWeekday)
        {
            builder.AppendRow(
                FormatWeekday(entry.Key),
                entry.Value.ToString(CultureInfo.InvariantCulture));
        }

        builder.AppendSectionBreak();

        builder.AppendRow("Stunde", "Anzahl");

        foreach (var entry in result.ProtocolsByHourOfDay.OrderBy(x => x.Key))
        {
            builder.AppendRow(
                $"{entry.Key:00}:00–{entry.Key:00}:59",
                entry.Value.ToString(CultureInfo.InvariantCulture));
        }

        return builder.ToFile(
            $"{CsvDocument.SanitizeFileName(metadata.GroupName)}_Basisstatistik.csv");
    }

    private static string FormatDateTime(DateTimeOffset value)
    {
        return value.ToString(
            "dd.MM.yyyy HH:mm",
            CultureInfo.GetCultureInfo("de-DE"));
    }

    private static string FormatNullableDateTime(DateTimeOffset? value)
    {
        return value?.ToString(
                   "dd.MM.yyyy HH:mm",
                   CultureInfo.GetCultureInfo("de-DE"))
               ?? string.Empty;
    }

    private static string FormatWeekday(DayOfWeek day)
    {
        return day switch
        {
            DayOfWeek.Monday => "Montag",
            DayOfWeek.Tuesday => "Dienstag",
            DayOfWeek.Wednesday => "Mittwoch",
            DayOfWeek.Thursday => "Donnerstag",
            DayOfWeek.Friday => "Freitag",
            DayOfWeek.Saturday => "Samstag",
            DayOfWeek.Sunday => "Sonntag",
            _ => day.ToString()
        };
    }
}