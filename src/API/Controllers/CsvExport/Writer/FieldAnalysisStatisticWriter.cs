using System.Globalization;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;

namespace API.Controllers.CsvExport.Writer;

public sealed class FieldAnalysisStatisticWriter
{
    public GeneratedCsvFile Write(
        FieldAnalysisStatisticResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var builder = new CsvDocument();
        var metadata = result.Metadata;

        builder.AppendRow("Kennzahl", "Wert");

        builder.AppendRow(
            "Protokollvorlage",
            metadata.TemplateName);

        builder.AppendRow(
            "Protokollvorlagen-ID",
            metadata.TemplateId);

        builder.AppendGroupNameRow(metadata.GroupName);

        builder.AppendRow(
            "Zeitraum von",
            FormatDateTime(metadata.StartTime));

        builder.AppendRow(
            "Zeitraum bis",
            FormatDateTime(metadata.EndTime));

        builder.AppendRow(
            "Analysiertes Feld",
            result.FieldName);

        builder.AppendRow(
            "Feld-ID",
            result.FieldId);

        builder.AppendRow(
            "Feldtyp",
            result.FieldType);

        builder.StartGroupSection();
        builder.AppendRow(
            "Gesamtanzahl Protokolle",
            metadata.TotalProtocols.ToString(
                CultureInfo.InvariantCulture));

        builder.AppendRow(
            "Protokolle mit Feld",
            result.ProtocolsWithField.ToString(
                CultureInfo.InvariantCulture));

        builder.AppendRow(
            "Protokolle ohne Feld",
            result.ProtocolsWithoutField.ToString(
                CultureInfo.InvariantCulture));

        builder.AppendRow(
            "Protokolle mit Wert",
            result.ProtocolsWithValue.ToString(
                CultureInfo.InvariantCulture));

        builder.AppendRow(
            "Protokolle ohne Wert",
            result.ProtocolsWithoutValue.ToString(
                CultureInfo.InvariantCulture));

        builder.AppendRow(
            "Ausgewertete Einzelwerte",
            result.EvaluatedValueCount.ToString(
                CultureInfo.InvariantCulture));

        builder.AppendRow(
            "Ungültige Werte",
            result.InvalidValueCount.ToString(
                CultureInfo.InvariantCulture));

        builder.AppendSectionBreak();

        WriteAnalysis(
            builder,
            result.Analysis);

        return builder.ToFile(
            $"{CsvDocument.SanitizeFileName(metadata.GroupName)}_" +
            $"Feldanalyse_" +
            $"{CsvDocument.SanitizeFileName(result.FieldName)}.csv");
    }

    // Placeholder file for a group whose templates do not contain the field. This way every group has a file.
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
            "Versionen gefunden. Es konnte daher keine Statistik berechnet werden.");

        return builder.ToFile(
            $"{CsvDocument.SanitizeFileName(bucket.GroupName)}_" +
            $"Feldanalyse_" +
            $"{CsvDocument.SanitizeFileName(fieldId)}.csv");
    }

    private static void WriteAnalysis(
        CsvDocument builder,
        FieldAnalysisData analysis)
    {
        switch (analysis)
        {
            case DistributionFieldAnalysisData distribution:
                WriteDistribution(
                    builder,
                    distribution);
                break;

            case NumericFieldAnalysisData numeric:
                WriteNumeric(
                    builder,
                    numeric);
                break;

            case MeasurementFieldAnalysisData measurement:
                WriteMeasurement(
                    builder,
                    measurement);
                break;

            case PersonalDataFieldAnalysisData personalData:
                WritePersonalData(
                    builder,
                    personalData);
                break;

            case CompositeFieldAnalysisData composite:
                WriteComposite(
                    builder,
                    composite);
                break;

            default:
                throw new NotSupportedException(
                    $"Der Analyse-Ergebnistyp " +
                    $"'{analysis.GetType().Name}' wird vom Writer " +
                    "noch nicht unterstützt.");
        }
    }

    private static void WriteNumeric(
        CsvDocument builder,
        NumericFieldAnalysisData numeric)
    {
        var culture = CultureInfo.GetCultureInfo("de-DE");
        var unitSuffix = string.IsNullOrWhiteSpace(numeric.Unit)
            ? string.Empty
            : $" {numeric.Unit}";

        // Says what the following key figures refer to.
        builder.AppendRow("Bezugsgröße", numeric.Subject);

        builder.AppendRow(
            "Anzahl Werte",
            numeric.ValidValueCount.ToString(CultureInfo.InvariantCulture));

        // The sum is only shown if it makes sense. It is the total over all protocols, not per protocol.
        if (numeric.Sum is not null)
        {
            builder.AppendRow(
                "Summe (alle Protokolle zusammen)",
                FormatDecimal(numeric.Sum, culture, unitSuffix));
        }

        builder.AppendRow("Minimum", FormatDecimal(numeric.Minimum, culture, unitSuffix));
        builder.AppendRow("Maximum", FormatDecimal(numeric.Maximum, culture, unitSuffix));
        builder.AppendRow("Durchschnitt", FormatDecimal(numeric.Average, culture, unitSuffix));
        builder.AppendRow("Median", FormatDecimal(numeric.Median, culture, unitSuffix));
    }

    private static string FormatDecimal(
        decimal? value,
        CultureInfo culture,
        string unitSuffix)
    {
        return value is null
            ? string.Empty
            : $"{value.Value.ToString("0.##", culture)}{unitSuffix}";
    }

    private static void WriteMeasurement(
        CsvDocument builder,
        MeasurementFieldAnalysisData measurement)
    {
        foreach (var item in measurement.Measurements)
        {
            builder.AppendRow(item.DisplayName);
            WriteNumeric(builder, item.Statistics);

            // Only blood sugar has special values (LO/LOW, HI/HIGH).
            if (string.Equals(item.Type, "BZ", StringComparison.Ordinal))
            {
                builder.AppendRow(
                    "Sonderwert LOW/LO",
                    item.LowCount.ToString(CultureInfo.InvariantCulture));

                builder.AppendRow(
                    "Sonderwert HIGH/HI",
                    item.HighCount.ToString(CultureInfo.InvariantCulture));
            }

            builder.AppendSectionBreak();
        }
    }

    private static void WritePersonalData(
        CsvDocument builder,
        PersonalDataFieldAnalysisData personalData)
    {
        if (personalData.Age is null)
        {
            return;
        }

        builder.AppendRow("Alter");
        WriteNumeric(builder, personalData.Age);
    }

    private static void WriteComposite(
        CsvDocument builder,
        CompositeFieldAnalysisData composite)
    {
        foreach (var item in composite.Items)
        {
            builder.AppendRow(item.DisplayName);
            WriteAnalysis(builder, item.Analysis);
            builder.AppendSectionBreak();
        }
    }

    private static void WriteDistribution(
        CsvDocument builder,
        DistributionFieldAnalysisData distribution)
    {
        builder.AppendRow(
            "Wert",
            "Anzahl",
            "Anteil in Prozent");

        foreach (var item in distribution.Values)
        {
            builder.AppendRow(
                item.Value,
                item.Count.ToString(
                    CultureInfo.InvariantCulture),
                item.Percentage.ToString(
                    "0.00",
                    CultureInfo.GetCultureInfo("de-DE")));
        }

        builder.AppendSectionBreak();

        builder.AppendRow(
            "Häufigster Wert",
            distribution.MostFrequentValue);

        builder.AppendRow(
            "Anzahl häufigster Wert",
            distribution.MostFrequentCount.ToString(
                CultureInfo.InvariantCulture));
    }

    private static string FormatDateTime(
        DateTimeOffset value)
    {
        return value.ToString(
            "dd.MM.yyyy HH:mm",
            CultureInfo.GetCultureInfo("de-DE"));
    }
}