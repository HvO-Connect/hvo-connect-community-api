using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class Time(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "Time";
    public override bool ValidateTemplate()
    {
        return !element.Name.IsNullOrWhiteSpace() || !element.ID.IsNullOrWhiteSpace();
    }

    public override bool ValidateFilledElements()
    {
        if (filledElement is null)
        {
            return false;
        }
        if (filledElement.Value.Count > 1)
        {
            return false;
        }
        if (filledElement.Value.FirstOrDefault().IsNullOrWhiteSpace())
        {
            return !CheckMandeatory();
        }
        // 00:00 is a valid time.
        return LocalDateTimeParser.IsAcceptedValue(filledElement.Value.FirstOrDefault(), requireTime: true);
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is { Value: not null })
        {
            var display = LocalDateTimeParser.DisplayTime(filledElement.Value.FirstOrDefault());
            ComposeLabelAbove(container, color, body =>
                body.Border((float)0.5)
                    .BorderColor(Colors.Black)
                    .ShrinkVertical()
                    .Padding(3)
                    .Text(display).FontColor(color));
        }
    }
}
