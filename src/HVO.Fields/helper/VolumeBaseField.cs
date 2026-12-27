using System.Text.Json;
using System.Text.Json.Serialization;
using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public abstract class VolumeBaseField(Element element, FilledElements? filledElement, bool? draft)
    : Fields(element, filledElement, draft)
{
    public override bool PreferFullWidth => true;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> AllowedEntryProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "EntryType",
        "SubstanceText",
        "Volume",
        "VolumeUnit",
        "Rate",
        "RateUnit",
        "Concentration",
        "ConcentrationUnit",
        "Time",
        "Start",
        "Stop",
        "Note"
    };

    private static readonly HashSet<string> AllowedVolumeInEntryTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "OralIntake",
        "Infusion",
        "Perfusor",
        "Bolus",
        "Injection",
        "Transfusion",
        "Flush",
        "Other"
    };

    private static readonly HashSet<string> AllowedVolumeOutEntryTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Urine",
        "BloodLoss",
        "Vomiting",
        "Drainage",
        "Stool",
        "Other"
    };

    protected virtual HashSet<string> AllowedEntryTypes =>
    Type == "VolumeIn" ? AllowedVolumeInEntryTypes : AllowedVolumeOutEntryTypes;

    private static readonly HashSet<string> AllowedVolumeUnits = new(StringComparer.OrdinalIgnoreCase)
    {
        "ml",
        "l",
        "µl"
    };

    private static readonly HashSet<string> AllowedRateUnits = new(StringComparer.OrdinalIgnoreCase)
    {
        "ml/h",
        "ml/min",
        "l/h",
        "l/min",
        "µl/h",
        "µl/min",
        "mg/h",
        "µg/min",
        "µg/kg/min",
        "IE/h",
        "IU/h",
        "mmol/h"
    };

    private static readonly HashSet<string> AllowedConcentrationUnits = new(StringComparer.OrdinalIgnoreCase)
    {
        "mg/ml",
        "µg/ml",
        "IE/ml",
        "IU/ml",
        "mmol/l",
        "mmol/ml",
        "%"
    };

    public override bool ValidateTemplate()
    {
        if (element.Name.IsNullOrWhiteSpace() || element.ID.IsNullOrWhiteSpace())
        {
            return false;
        }

        if (element.Options is not null && element.Options.Count > 0)
        {
            return false;
        }

        return true;
    }

    public override bool ValidateFilledElements()
    {
        try
        {
            if (filledElement?.Value is null)
            {
                return false;
            }

            if (filledElement.Value.All(value => value.IsNullOrWhiteSpace()))
            {
                return !CheckMandeatory();
            }

            var entries = ConvertToVolumeEntries();

            if (entries.Count == 0)
            {
                return !CheckMandeatory();
            }

            return entries.All(ValidateEntry);
        }
        catch
        {
            return false;
        }
    }

    protected virtual bool ValidateEntry(VolumeEntry entry)
    {
        if (entry.IsEmpty())
        {
            return false;
        }

        if (entry.EntryType.IsNullOrWhiteSpace() || !AllowedEntryTypes.Contains(entry.EntryType!))
        {
            return false;
        }

        var hasMeasurement =
            entry.Volume is not null ||
            entry.Rate is not null;

        if (!hasMeasurement)
        {
            return false;
        }

        if (entry.Volume is < 0)
        {
            return false;
        }

        if (entry.Rate is < 0)
        {
            return false;
        }

        if (entry.Concentration is < 0)
        {
            return false;
        }

        if (entry.Volume is not null)
        {
            if (entry.VolumeUnit.IsNullOrWhiteSpace())
            {
                return false;
            }

            if (!AllowedVolumeUnits.Contains(entry.VolumeUnit!))
            {
                return false;
            }
        }

        if (entry.Volume is null && !entry.VolumeUnit.IsNullOrWhiteSpace())
        {
            return false;
        }

        if (entry.Rate is not null)
        {
            if (entry.RateUnit.IsNullOrWhiteSpace())
            {
                return false;
            }

            if (!AllowedRateUnits.Contains(entry.RateUnit!))
            {
                return false;
            }
        }

        if (entry.Rate is null && !entry.RateUnit.IsNullOrWhiteSpace())
        {
            return false;
        }

        if (entry.Concentration is not null)
        {
            if (entry.ConcentrationUnit.IsNullOrWhiteSpace())
            {
                return false;
            }

            if (!AllowedConcentrationUnits.Contains(entry.ConcentrationUnit!))
            {
                return false;
            }
        }

        if (entry.Concentration is null && !entry.ConcentrationUnit.IsNullOrWhiteSpace())
        {
            return false;
        }

        if (entry.Start is not null && entry.Stop is not null && entry.Stop < entry.Start)
        {
            return false;
        }

        return true;
    }

    protected List<VolumeEntry> ConvertToVolumeEntries()
    {
        if (filledElement?.Value is null)
        {
            return new List<VolumeEntry>();
        }

        var result = new List<VolumeEntry>();

        foreach (var raw in filledElement.Value.Where(v => !v.IsNullOrWhiteSpace()))
        {
            using var doc = JsonDocument.Parse(raw!);

            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("Volume entry must be a JSON object.");
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!AllowedEntryProperties.Contains(prop.Name))
                {
                    throw new JsonException($"Disallowed property in volume entry: '{prop.Name}'");
                }
            }

            var entry = JsonSerializer.Deserialize<VolumeEntry>(raw, JsonOptions);

            if (entry is null)
            {
                throw new JsonException("Volume entry could not be deserialized.");
            }

            result.Add(entry);
        }

        return result;
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null })
        {
            return;
        }

        var entries = ConvertToVolumeEntries();

        if (entries.Count == 0)
        {
            return;
        }

        var totalVolumeMl = CalculateTotalVolumeMl(entries);
        var totalLabel = Type == "VolumeIn" ? Loc("VOLUME_TOTAL_IN") : Loc("VOLUME_TOTAL_OUT");

        container.Column(column =>
        {
            column.Item().Text(element.Name).Bold().FontColor(color);

            column.Item()
                .Border((float)0.5)
                .BorderColor(color)
                .Padding(3)
                .Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(2);
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                        columns.RelativeColumn(2);
                    });

                    table.Cell().Text(Loc("VOLUME_SUBSTANCE")).Bold().FontColor(color);
                    table.Cell().Text(Loc("VOLUME_VOLUME")).Bold().FontColor(color);
                    table.Cell().Text(Loc("VOLUME_RATE")).Bold().FontColor(color);
                    table.Cell().Text(Loc("VOLUME_CONCENTRATION")).Bold().FontColor(color);
                    table.Cell().Text(Loc("VOLUME_TIME_NOTE")).Bold().FontColor(color);

                    foreach (var entry in entries)
                    {
                        table.Cell().Text(FormatSubstance(entry)).FontColor(color);

                        table.Cell().Text(FormatValue(entry.Volume, entry.VolumeUnit)).FontColor(color);

                        table.Cell().Text(FormatValue(entry.Rate, entry.RateUnit)).FontColor(color);

                        table.Cell().Text(FormatValue(entry.Concentration, entry.ConcentrationUnit)).FontColor(color);

                        table.Cell().Text(FormatTimeAndNote(entry)).FontColor(color);
                    }
                });

                column.Item()
                    .PaddingTop(4)
                    .AlignRight()
                    .Text($"{totalLabel}: {FormatTotalVolume(totalVolumeMl)}")
                    .Bold()
                    .FontColor(color);
        });
    }

    private static string FormatSubstance(VolumeEntry entry)
    {
        if (entry.EntryType.IsNullOrWhiteSpace())
        {
            return entry.SubstanceText ?? "";
        }

        if (entry.SubstanceText.IsNullOrWhiteSpace())
        {
            return entry.EntryType!;
        }

        return $"{entry.EntryType}: {entry.SubstanceText}";
    }

    private static string FormatValue(decimal? value, string? unit)
    {
        if (value is null)
        {
            return "";
        }

        return unit.IsNullOrWhiteSpace()
            ? value.Value.ToString()
            : $"{value.Value} {unit}";
    }

    private static string FormatTimeAndNote(VolumeEntry entry)
    {
        var parts = new List<string>();

        if (entry.Time is not null)
        {
            parts.Add(LocalDateTimeParser.FormatDateTime(entry.Time.Value));
        }

        if (entry.Start is not null || entry.Stop is not null)
        {
            var start = entry.Start is null ? "" : LocalDateTimeParser.FormatDateTime(entry.Start.Value);
            var stop = entry.Stop is null ? "" : LocalDateTimeParser.FormatDateTime(entry.Stop.Value);
            parts.Add($"{start} - {stop}".Trim());
        }

        if (!entry.Note.IsNullOrWhiteSpace())
        {
            parts.Add(entry.Note!);
        }

        return string.Join(" | ", parts);
    }

    private static decimal CalculateTotalVolumeMl(List<VolumeEntry> entries)
    {
        decimal totalMl = 0;

        foreach (var entry in entries)
        {
            if (entry.Volume is not null && !entry.VolumeUnit.IsNullOrWhiteSpace())
            {
                totalMl += ConvertVolumeToMl(entry.Volume.Value, entry.VolumeUnit!);
                continue;
            }

            var calculatedFromRate = TryCalculateVolumeFromRateMl(entry);

            if (calculatedFromRate is not null)
            {
                totalMl += calculatedFromRate.Value;
            }
        }

        return totalMl;
    }

    private static decimal ConvertVolumeToMl(decimal value, string unit)
    {
        return unit.Trim().ToLowerInvariant() switch
        {
            "ml" => value,
            "l" => value * 1000,
            "µl" => value / 1000,
            _ => 0
        };
    }

    private static decimal? TryCalculateVolumeFromRateMl(VolumeEntry entry)
    {
        if (entry.Rate is null || entry.RateUnit.IsNullOrWhiteSpace())
        {
            return null;
        }

        if (entry.Start is null || entry.Stop is null)
        {
            return null;
        }

        // Real duration, also when the clocks change
        var duration = LocalDateTimeParser.Duration(entry.Start.Value, entry.Stop.Value);
        if (duration <= TimeSpan.Zero)
        {
            return null;
        }

        var hours = (decimal)duration.TotalHours;
        var minutes = (decimal)duration.TotalMinutes;

        return entry.RateUnit.Trim().ToLowerInvariant() switch
        {
            "ml/h" => entry.Rate.Value * hours,
            "ml/min" => entry.Rate.Value * minutes,
            "l/h" => entry.Rate.Value * 1000 * hours,
            "l/min" => entry.Rate.Value * 1000 * minutes,
            "µl/h" => entry.Rate.Value / 1000 * hours,
            "µl/min" => entry.Rate.Value / 1000 * minutes,

            _ => null
        };
    }

    private static string FormatTotalVolume(decimal totalMl)
    {
        return $"{totalMl:0.##} ml";
    }
}

public class VolumeEntry
{
    public string? EntryType { get; set; }
    public string? SubstanceText { get; set; }

    public decimal? Volume { get; set; }
    public string? VolumeUnit { get; set; }

    public decimal? Rate { get; set; }
    public string? RateUnit { get; set; }

    public decimal? Concentration { get; set; }
    public string? ConcentrationUnit { get; set; }

    [JsonConverter(typeof(NullableLocalDateTimeJsonConverter))]
    public DateTime? Time { get; set; }
    [JsonConverter(typeof(NullableLocalDateTimeJsonConverter))]
    public DateTime? Start { get; set; }
    [JsonConverter(typeof(NullableLocalDateTimeJsonConverter))]
    public DateTime? Stop { get; set; }

    public string? Note { get; set; }

    public bool IsEmpty()
    {
        return string.IsNullOrWhiteSpace(SubstanceText)
               && Volume is null
               && string.IsNullOrWhiteSpace(VolumeUnit)
               && Rate is null
               && string.IsNullOrWhiteSpace(RateUnit)
               && Concentration is null
               && string.IsNullOrWhiteSpace(ConcentrationUnit)
               && Time is null
               && Start is null
               && Stop is null
               && string.IsNullOrWhiteSpace(Note);
    }
}