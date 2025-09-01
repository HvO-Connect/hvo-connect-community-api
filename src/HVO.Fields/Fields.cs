using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public abstract class Fields : IComponent
{
    protected Element element;
    protected FilledElements? filledElement;
    private readonly bool? _draft;


    protected CultureInfo CultureInfo { get; set; } = CultureInfo.InvariantCulture;
    public abstract string Type { get; }
    protected Color DefaultColor { get; set; } = Colors.Black;
    protected Color HistoryColor { get; set; } = Colors.Grey.Lighten1;

    protected Fields(Element element, FilledElements? filledElement, bool? draft)
    {
        this.element = element;
        this.filledElement = filledElement;
        this._draft = draft;
    }

    public abstract bool ValidateTemplate();

    public abstract bool ValidateFilledElements();

    public abstract void Compose(IContainer container, Color color);

    public void Compose(IContainer container)
    {
        ComposeWithHistory(container);

    }

    public bool ValidateByRegex(string? value)
    {
        return string.IsNullOrEmpty(element.Regex) || (!string.IsNullOrEmpty(value) && Regex.IsMatch(value, element.Regex));
    }

    public bool CheckMandeatory()
    {
        if (_draft == true)
        {
            return false;
        }

        if (filledElement?.DeactivateMandatory == true && element.AbleToDeactivateMandatory == true)
        {
            return false;
        }

        return element.Mandatory ?? false;
    }

    protected List<OptionClass> convertToOptionClasses()
    {
        if (element.Options == null)
        {
            throw new InvalidOperationException("Options cannot be null.");
        }

        return element.Options
            .Select(jsonString => JsonSerializer.Deserialize<OptionClass>(jsonString)!)
            .ToList();
    }

    protected List<ValueClass?> convertToValueClasses()
    {
        if (filledElement?.Value == null)
        {
            return new List<ValueClass?>();
        }

        return filledElement.Value
            .Select(jsonString => JsonSerializer.Deserialize<ValueClass>(jsonString ?? throw new ArgumentNullException(nameof(jsonString))))
            .ToList();
    }

    protected void ComposeWithHistory(IContainer container)
    {
        if (filledElement is { Value: not null })
        {
            container.Column(column =>
            {
                column.Item().Component(new FieldWrapper(this, DefaultColor));

                // History
                if (filledElement.History != null && filledElement.History.Any())
                {
                    column.Item().PaddingTop(5).Text("").FontSize(8).Italic();

                    foreach (var historyEntry in filledElement.History.OrderByDescending(h => h.ModifiedAt))
                    {
                        column.Item().Row(row =>
                        {
                            row.Spacing(5);
                            row.RelativeItem().Text($"{historyEntry.ModifiedAt:dd.MM.yyyy HH:mm}").FontSize(7);
                            row.RelativeItem().Text($"{historyEntry.ModifiedBy}").FontSize(7);

                            // Für die Darstellung der historischen Werte eine eigene Fields-Instanz erzeugen,
                            // damit die aktuellen FilledElements nicht überschrieben werden.
                            var histFilled = new FilledElements
                            {
                                ID = filledElement.ID ?? Guid.NewGuid().ToString(),
                                Value = historyEntry.Value,
                                DeactivateMandatory = historyEntry.DeactivateMandatory,
                                History = null
                            };

                            // Neue Instanz der konkreten Field-Klasse erstellen (Konstruktor: Element, FilledElements?, bool?)
                            var histField = (Fields)Activator.CreateInstance(this.GetType(), element, histFilled, _draft)!;
                            row.RelativeItem().Component(new FieldWrapper(histField, HistoryColor));
                        });
                    }
                }
            });
        }
    }
}

public class FieldWrapper : IComponent
{
    private readonly Fields _field;
    private readonly Color _color;

    public FieldWrapper(Fields field, Color color)
    {
        _field = field;
        _color = color;
    }

    public void Compose(IContainer container)
    {
        _field.Compose(container, _color);
    }
}
