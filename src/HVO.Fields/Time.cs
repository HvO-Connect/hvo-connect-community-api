using HVO.Domain;
using Quartz.Util;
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
        //Check if the value is a valid time by parsing it
        if (DateTime.TryParse(filledElement.Value.FirstOrDefault(), out var time))
        {
            return time.TimeOfDay != TimeSpan.Zero;
        }
        return false;

    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is { Value: not null })
        {
            DateTime.TryParse(filledElement.Value.FirstOrDefault(), out var time);
            container.Column(column =>
            {
                column.Item()
                    .Row(row =>
                    {
                        row.Spacing(5);
                        row.RelativeItem().Text(element.Name).Bold().FontColor(color);
                        row.RelativeItem(2)
                            .Border((float)0.5)
                            .BorderColor(Colors.Black)
                            .ShrinkVertical()
                            .Padding(3)
                            .Text(time.ToString("HH:mm")).FontColor(color);
                    });
            });
        }
    }
}
