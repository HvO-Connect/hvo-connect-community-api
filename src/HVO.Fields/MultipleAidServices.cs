using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class MultipleAidServices(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "MultipleAidServices";

    private readonly List<string> _allowed = new()
    {
        "PatientName",
        "Time",
        "AidDescription"
    };

    public override bool ValidateTemplate()
    {
        try
        {
            if (element.Options is null || element.Name.IsNullOrWhiteSpace())
                return false;

            var optionClasses = convertToOptionClasses();
            return optionClasses.All(x => _allowed.Contains(x.Type));
        }
        catch
        {
            return false;
        }
    }

    public override bool ValidateFilledElements()
    {
        try
        {
            if (filledElement is null)
                return false;

            if (filledElement.Value.All(v => v.IsNullOrWhiteSpace()))
                return !CheckMandeatory();

            var optionClasses = convertToOptionClasses();
            var entries = convertToMultipleValueClasses<MultipleAidEntry>();
            if (entries.Count == 0)
                return false;

            var allowedTypes = optionClasses.Select(o => (o.Type ?? string.Empty).ToLowerInvariant()).ToHashSet();

            var anyNonEmpty = entries.Any(e =>
                !string.IsNullOrWhiteSpace(e.PatientName) || !string.IsNullOrWhiteSpace(e.Time) || !string.IsNullOrWhiteSpace(e.AidDescription)
            );

            if (!anyNonEmpty && CheckMandeatory())
                return false;

            if (CheckMandeatory())
            {
                var hasFullEntry = entries.Any(e =>
                    !string.IsNullOrWhiteSpace(e.PatientName) && !string.IsNullOrWhiteSpace(e.Time) && !string.IsNullOrWhiteSpace(e.AidDescription)
                );

                if (!hasFullEntry)
                    return false;
            }

            foreach (var e in entries)
            {
                if (!string.IsNullOrWhiteSpace(e.Time))
                {
                    if (!LocalDateTimeParser.IsAcceptedValue(e.Time))
                        return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null })
            return;

        var entries = convertToMultipleValueClasses<MultipleAidEntry>();
        if (entries.Count == 0)
            return;

        var optionClasses = convertToOptionClasses();

        static string NormalizeType(string? t) => (t ?? string.Empty).Replace(" ", string.Empty).ToLowerInvariant();

        container.Column(column =>
        {
            column.Item().Text(element.Name).Bold().FontColor(color);

            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.PatientName) && string.IsNullOrWhiteSpace(entry.Time) && string.IsNullOrWhiteSpace(entry.AidDescription))
                    continue;

                column.Item().PaddingTop(4).Border((float)0.5).BorderColor(color).Padding(6).Column(c =>
                {
                    // Order: time, description, name of the patient
                    var displayTime = LocalDateTimeParser.DisplayTime(entry.Time);

                    var timeOption = optionClasses.FirstOrDefault(o => NormalizeType(o.Type) == "time");
                    if (!string.IsNullOrWhiteSpace(displayTime) || timeOption != null)
                    {
                        var timeLabel = timeOption != null && !string.IsNullOrWhiteSpace(timeOption.Name) ? timeOption.Name : (timeOption?.Type ?? "Time");
                        c.Item().Text($"{timeLabel}: {displayTime}").FontColor(color).FontSize(9);
                    }

                    var descOption = optionClasses.FirstOrDefault(o => NormalizeType(o.Type) == "aiddescription");
                    var descValue = entry.AidDescription ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(descValue) || descOption != null)
                    {
                        var descLabel = descOption != null && !string.IsNullOrWhiteSpace(descOption.Name) ? descOption.Name : (descOption?.Type ?? "AidDescription");
                        c.Item().Text($"{descLabel}: {descValue}").FontColor(color).FontSize(9);
                    }

                    var patientOption = optionClasses.FirstOrDefault(o => NormalizeType(o.Type) == "patientname");
                    var patientValue = entry.PatientName ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(patientValue) || patientOption != null)
                    {
                        var patientLabel = patientOption != null && !string.IsNullOrWhiteSpace(patientOption.Name) ? patientOption.Name : (patientOption?.Type ?? "PatientName");
                        c.Item().Text($"{patientLabel}: {patientValue}").FontColor(color).FontSize(9);
                    }
                });
            }
        });
    }
}
