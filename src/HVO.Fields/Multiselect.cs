using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class Multiselect(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "Multiselect";
    public override bool ValidateTemplate()
    {
        if (!element.Name.IsNullOrWhiteSpace())
        {
            if (element.Options is not null && element.Options.Count > 0)
                return true;

            if (element.OwnText is not null && element.OwnText == true)
                return true;
        }

        return false;
    }

    public override bool ValidateFilledElements()
    {
        if (filledElement?.Value is null)
        {
            return false;
        }
        if (filledElement.Value.All(x => x.IsNullOrWhiteSpace()))
        {
            return !CheckMandeatory();
        }
        if (element.OwnText is not null && element.OwnText == true)
        {
            return filledElement.Value.Count > 0 && element.Options != null;
        }
        return filledElement.Value.Count > 0 && element.Options != null && filledElement.Value.All(element.Options.Contains);
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is { Value: not null })
        {
            ComposeLabelAbove(container, color, body =>
                body.Border((float)0.5)
                    .BorderColor(color)
                    .ShrinkVertical()
                    .Padding(3)
                    .Text(string.Join(", ", filledElement.Value)).FontColor(color));
        }
    }
}
