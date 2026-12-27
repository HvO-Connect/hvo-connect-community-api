using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class Checkbox(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "Checkbox";
    public override bool RenderWhenEmpty => true;
    public override bool ValidateTemplate()
    {
        return !element.Name.IsNullOrWhiteSpace() && (element.Options == null || element.Options.Count == 0);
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
        return bool.TryParse(filledElement.Value.FirstOrDefault(), out _);
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is { Value: not null })
        {
            bool.TryParse(filledElement.Value.FirstOrDefault(), out var value);
            ComposeLabelAbove(container, color, body =>
                body.Border((float)0.5)
                    .BorderColor(color)
                    .ShrinkVertical()
                    .Padding(3)
                    .Text(value ? "X" : "").FontColor(color));
        }
    }
}
