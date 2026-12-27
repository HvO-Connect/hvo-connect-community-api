using System.Text.Json;
using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class MultipleCheckbox(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    public override string Type => "MultipleCheckbox";

    public override bool ValidateTemplate()
    {
        if (element.Options is not null)
        {
            return !element.Name.IsNullOrWhiteSpace() && element.Options.Count > 0;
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
        if (element.Options is null || element.Options.Count == 0)
            return false;

        var selected = new HashSet<string>(filledElement.Value.Where(v => !v.IsNullOrWhiteSpace()));
        var optionSet = new HashSet<string>(element.Options);

        if (CheckMandeatory())
        {
            // A required field needs all options.
            return optionSet.SetEquals(selected);
        }

        // Otherwise, only existing options are allowed.
        return selected.IsSubsetOf(optionSet);
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is { Value: not null } && element.Options is not null)
        {
            var selection = element.Options.ToDictionary(opt => opt, opt => false);

            foreach (var v in filledElement.Value)
            {
                if (v.IsNullOrWhiteSpace())
                    continue;

                if (selection.ContainsKey(v))
                    selection[v] = true;
            }

            ComposeLabelAbove(container, color, body =>
                body.Border((float)0.5)
                    .BorderColor(color)
                    .ShrinkVertical()
                    .Padding(3)
                    .Column(list =>
                    {
                        foreach (var kv in selection)
                        {
                            var label = kv.Key;
                            var selectedStr = kv.Value ? "X" : " ";
                            list.Item().Text($"{label} [{selectedStr}]").FontColor(color);
                        }
                    }));
        }
    }
}
