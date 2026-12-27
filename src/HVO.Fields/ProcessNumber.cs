using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class ProcessNumber(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "ProcessNumber";
    public override bool RenderWhenEmpty => true;
    public override bool ValidateTemplate()
    {
        return !element.Name.IsNullOrWhiteSpace();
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
            return CheckMandeatory();
        }

        return ValidateByRegex(filledElement!.Value.FirstOrDefault());
    }

    public override void Compose(IContainer container, Color color)
    {
        var value = filledElement?.Value?.FirstOrDefault() ?? string.Empty;

        ComposeLabelAbove(container, color, body =>
            body.Border((float)0.5)
                .BorderColor(color)
                .ShrinkVertical()
                .Padding(3)
                .Text(value).FontColor(color));
    }
}
