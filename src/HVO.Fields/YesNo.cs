using HVO.Domain;
using Quartz.Util;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class YesNo(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "YesNo";
    public override bool ValidateTemplate()
    {
        if (element.Options is null)
        {
            return false;
        }
        var options = convertToOptionClasses();
        return !element.Name.IsNullOrWhiteSpace() && options.Count == 2 && options.All(x => bool.TryParse(x.Type, out _)) && options.All(x => !x.Name.IsNullOrWhiteSpace()) && options[0].Type != options[1].Type;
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
        return filledElement.Value.FirstOrDefault().IsNullOrWhiteSpace() ? CheckMandeatory() : bool.TryParse(filledElement!.Value.FirstOrDefault(), out _);
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is not { Value: not null })
        {
            return;
        }

        var options = convertToOptionClasses();
        bool.TryParse(filledElement.Value.FirstOrDefault(), out var boolValue);
        bool.TryParse(options[0].Type, out var result1);
        bool.TryParse(options[1].Type, out var result2);
        var value = boolValue == result1 ? options[0].Name : boolValue == result2 ? options[1].Name : " ";
        container.Column(column =>
        {
            column.Item()
                .Row(row =>
                {
                    row.Spacing(5);
                    row.RelativeItem().Text(element.Name).Bold().FontColor(color);
                    row.RelativeItem(2)
                        .Border((float)0.5)
                        .BorderColor(color)
                        .ShrinkVertical()
                        .Padding(3)
                        .Text(value).FontColor(color);
                });
        });
    }
}
