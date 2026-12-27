using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

// Working hours, one entry per helper: UserName, start and end. UserId is only set for users of the system.
public class MultipleHelperHours(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "MultipleHelperHours";

    public override bool ValidateTemplate()
    {
        return !element.Name.IsNullOrWhiteSpace();
    }

    public override bool ValidateFilledElements()
    {
        try
        {
            if (filledElement is null)
                return false;

            if (filledElement.Value.All(v => v.IsNullOrWhiteSpace()))
                return !CheckMandeatory();

            var entries = convertToMultipleValueClasses<MultipleHelperHoursEntry>();
            if (entries.Count == 0)
                return false;

            var anyNonEmpty = entries.Any(e =>
                !string.IsNullOrWhiteSpace(e.UserName) || !string.IsNullOrWhiteSpace(e.Start) || !string.IsNullOrWhiteSpace(e.End)
            );

            if (!anyNonEmpty)
                return !CheckMandeatory();

            if (CheckMandeatory())
            {
                var hasFullEntry = entries.Any(e =>
                    !string.IsNullOrWhiteSpace(e.UserName) && !string.IsNullOrWhiteSpace(e.Start) && !string.IsNullOrWhiteSpace(e.End)
                );

                if (!hasFullEntry)
                    return false;
            }

            foreach (var e in entries)
            {
                // Empty rows are allowed, all others must be complete.
                if (string.IsNullOrWhiteSpace(e.UserName) && string.IsNullOrWhiteSpace(e.Start) && string.IsNullOrWhiteSpace(e.End))
                    continue;

                if (e.UserName.IsNullOrWhiteSpace() || e.Start.IsNullOrWhiteSpace() || e.End.IsNullOrWhiteSpace())
                    return false;

                // Empty if the name was typed by hand
                if (!e.UserId.IsNullOrWhiteSpace() && !Guid.TryParse(e.UserId, out _))
                    return false;

                if (!LocalDateTimeParser.TryParseDateTimeLenient(e.Start, out var start))
                    return false;

                if (!LocalDateTimeParser.TryParseDateTimeLenient(e.End, out var end))
                    return false;

                if (end < start)
                    return false;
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

        var entries = convertToMultipleValueClasses<MultipleHelperHoursEntry>();
        if (entries.Count == 0)
            return;

        container.Column(column =>
        {
            column.Item().Text(element.Name).Bold().FontColor(color);

            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.UserName) && string.IsNullOrWhiteSpace(entry.Start) && string.IsNullOrWhiteSpace(entry.End))
                    continue;

                column.Item().PaddingTop(4).Border((float)0.5).BorderColor(color).Padding(6).Column(c =>
                {
                    if (!string.IsNullOrWhiteSpace(entry.UserName))
                        c.Item().Text($"{Loc("MULTIPLEHELPERHOURS_NAME")}: {entry.UserName}").FontColor(color).FontSize(9);

                    var startDisplay = LocalDateTimeParser.DisplayDateTime(entry.Start);
                    c.Item().Text($"{Loc("MULTIPLEHELPERHOURS_START")}: {startDisplay}").FontColor(color).FontSize(9);

                    var endDisplay = LocalDateTimeParser.DisplayDateTime(entry.End);
                    c.Item().Text($"{Loc("MULTIPLEHELPERHOURS_END")}: {endDisplay}").FontColor(color).FontSize(9);
                });
            }
        });
    }
}
