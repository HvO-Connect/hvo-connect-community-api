using System.Globalization;
using System.Resources;
using System.Text.Json;
using System.Text.RegularExpressions;
using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public abstract class Fields : IComponent
{
    private static readonly ResourceManager Resources =
        new("HVO.Fields.Fields", typeof(Fields).Assembly);

    protected Element element;
    protected FilledElements? filledElement;
    private readonly bool? _draft;

    protected CultureInfo CultureInfo { get; private set; } = CultureInfo.InvariantCulture;

    public string Language
    {
        get => CultureInfo.Name;
        set
        {
            try { CultureInfo = new CultureInfo(value); }
            catch { CultureInfo = CultureInfo.InvariantCulture; }
        }
    }

    protected string Loc(string key) =>
        Resources.GetString(key, CultureInfo)
        ?? Resources.GetString(key, CultureInfo.InvariantCulture)
        ?? key;

    public abstract string Type { get; }
    public virtual bool PreferFullWidth => false;
    public virtual bool RenderWhenEmpty => false;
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

    protected void ComposeLabelAbove(IContainer container, Color color, Action<IContainer> body)
    {
        container.Column(column =>
        {
            column.Item()
                .Text(element.Name)
                .Bold()
                .FontColor(color);

            column.Item()
                .PaddingTop(2)
                .Element(body);
        });
    }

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

        // A field that was deactivated, by hand or by a condition, is not required.
        if ((filledElement?.DeactivateMandatory == true && element.AbleToDeactivateMandatory == true)
            || filledElement?.MandatoryDeactivatedByRuleset == true 
            || filledElement?.HiddenByRuleset == true)
        {
            return false;
        }

        return element.Mandatory ?? false;
    }

    private bool HasValue()
    {
        return filledElement?.Value != null
            && filledElement.Value.Any(value => !value.IsNullOrWhiteSpace());
    }

    private bool IsMandatoryDeactivated()
    {
        return element.Mandatory == true
            && (
                (filledElement?.DeactivateMandatory == true && element.AbleToDeactivateMandatory == true)
                || filledElement?.MandatoryDeactivatedByRuleset == true
            );
    }

    private string GetMandatoryDeactivatedText()
    {
        if (filledElement?.MandatoryDeactivatedByRuleset == true)
        {
            return Loc("MANDATORY_FIELD_DEACTIVATED_BY_RULESET");
        }

        return Loc("MANDATORY_FIELD_DEACTIVATED");
    }

    private void ComposeMandatoryDeactivatedInfo(IContainer container, Color fontColor, Color color)
    {
        container.Column(column =>
        {
            column.Item()
                .Text(element.Name)
                .Bold()
                .FontColor(fontColor);

            column.Item()
                .PaddingTop(2)
                .Text(GetMandatoryDeactivatedText())
                .FontSize(8)
                .Italic()
                .FontColor(color);
        });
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

    protected List<T?> convertToMultipleValueClasses<T>()
    {
        if (filledElement?.Value == null)
        {
            return new List<T?>();
        }

        return filledElement.Value
            .Select(jsonString => JsonSerializer.Deserialize<T>(jsonString ?? throw new ArgumentNullException(nameof(jsonString))))
            .ToList();
    }

    protected void ComposeWithHistory(IContainer container)
    {
        if (filledElement?.HiddenByRuleset == true)
        {
            return;
        }
        
        if (!HasValue() && !IsMandatoryDeactivated() && !RenderWhenEmpty)
        {
            return;
        }

            container.Column(column =>
            {
                if (IsMandatoryDeactivated() && !HasValue())
                {
                    column.Item()
                        .ShowEntire()
                        .Element(c => ComposeMandatoryDeactivatedInfo(c, DefaultColor, Colors.Grey.Darken1));
                }
                else
                {
                    column.Item()
                        .ShowEntire()
                        .Component(new FieldWrapper(this, DefaultColor));
                }

                if (filledElement?.History != null && filledElement.History.Any())
                {
                    column.Item().PaddingTop(5).Text("").FontSize(8).Italic();

                    foreach (var historyEntry in filledElement.History.OrderByDescending(h => h.ModifiedAt))
                    {
                        if (historyEntry.HiddenByRuleset == true)
                        {
                            continue;
                        }
                        // Uses its own instance, so that the current values are not overwritten.
                        var histFilled = new FilledElements
                        {
                            ID = filledElement.ID ?? Guid.NewGuid().ToString(),
                            Value = historyEntry.Value,
                            DeactivateMandatory = historyEntry.DeactivateMandatory,
                            MandatoryDeactivatedByRuleset = historyEntry.MandatoryDeactivatedByRuleset,
                            HiddenByRuleset = historyEntry.HiddenByRuleset,
                            History = null
                        };

                        var histField = (Fields)Activator.CreateInstance(this.GetType(), element, histFilled, _draft)!;
                        histField.Language = Language;
                        var historyIsMandatoryDeactivated = histField.IsMandatoryDeactivated() && !histField.HasValue();

                        // Date and user have their own line, so that the old value gets the full width.
                        column.Item().Row(row =>
                        {
                            row.Spacing(5);
                            // ModifiedAt is UTC.
                            row.RelativeItem().Text(LocalDateTimeParser.FormatDateTime(LocalDateTimeParser.InstantToLocal(historyEntry.ModifiedAt))).FontSize(7);
                            row.RelativeItem().Text($"{historyEntry.ModifiedBy}").FontSize(7);
                        });

                        if (historyIsMandatoryDeactivated)
                        {
                            column.Item()
                                .PaddingTop(2)
                                .ShowEntire()
                                .Element(c => histField.ComposeMandatoryDeactivatedInfo(c, HistoryColor, HistoryColor));
                        }
                        else
                        {
                            column.Item()
                                .PaddingTop(2)
                                .ShowEntire()
                                .Component(new FieldWrapper(histField, HistoryColor));
                        }
                    }
                }
            });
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
