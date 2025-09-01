using System.Text.Json;
using HVO.Domain;
using Quartz.Util;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class Personaldata(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    private readonly List<string> _personaldata = ["Firstname", "Lastname", "Birthday", "Gender"];
    public override string Type => "Personaldata";
    public override bool ValidateTemplate()
    {
        try
        {
            if (element.Options is null)
            {
                return false;
            }
            if (element.Options.Count > _personaldata.Count)
            {
                return false;
            }
            var optionClasses = convertToOptionClasses();
            return optionClasses.All(x => _personaldata.Contains(x.Type));

        }
        catch (Exception e)
        {
            return false;
        }
    }

    public override bool ValidateFilledElements()
    {
        try
        {
            if (filledElement is null)
            {
                return false;
            }
            if (filledElement.Value.Any(v => v.IsNullOrWhiteSpace()))
            {
                return !CheckMandeatory();
            }
            List<ValueClass> valueClasses = filledElement.Value
                .Select(jsonString => JsonSerializer.Deserialize<ValueClass>(jsonString)).ToList()!;

            var optionClasses = convertToOptionClasses();
            if (optionClasses.Count != valueClasses.Count)
            {
                return false;
            }
            if (valueClasses.FirstOrDefault()!.Name.IsNullOrWhiteSpace())
            {
                return valueClasses.All(x =>
                    (!x.Value.IsNullOrWhiteSpace() || !CheckMandeatory()) &&
                    optionClasses.Any(option => option.Type == x.Type));
            }

            {
                if (!valueClasses.All(x => optionClasses.Any(option => option.Name == x.Name)))
                {
                    return false;
                }
            }
            var nullCheck = valueClasses.All(x => (!x.Value.IsNullOrWhiteSpace() || !CheckMandeatory()));
            return nullCheck && valueClasses.All(x => optionClasses.Any(option => option.Type == x.Type));

        }
        catch (Exception e)
        {
            return false;
        }
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is { Value: not null } && element is { Options: not null })
        {
            var options = convertToOptionClasses();
            var values = convertToValueClasses();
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
                            .Column(innerColumn =>
                            {
                                innerColumn.Item().Row(innerRow =>
                                {
                                    var indexFirstname = options.FindIndex(x => x.Type == "Firstname");
                                    if (indexFirstname == -1)
                                    {
                                        return;
                                    }

                                    var firstName = values[indexFirstname]?.Value;
                                    innerRow.Spacing(5);
                                    innerRow.RelativeItem().Text(options[indexFirstname].Name + ":").Bold().FontColor(color);
                                    innerRow.RelativeItem(2).Text(firstName).FontColor(color);
                                });
                                innerColumn.Item().Row(innerRow =>
                                {
                                    var indexLastname = options.FindIndex(x => x.Type == "Lastname");
                                    if (indexLastname == -1)
                                    {
                                        return;
                                    }
                                    var lastName = values[indexLastname]?.Value;
                                    innerRow.Spacing(5);
                                    innerRow.RelativeItem().Text(options[indexLastname].Name + ":").Bold().FontColor(color);
                                    innerRow.RelativeItem(2).Text(lastName).FontColor(color);
                                });
                                innerColumn.Item().Row(innerRow =>
                                {
                                    var indexBirthday = options.FindIndex(x => x.Type == "Birthday");
                                    if (indexBirthday == -1)
                                    {
                                        return;
                                    }
                                    var birthday = values[indexBirthday]?.Value;
                                    innerRow.Spacing(5);
                                    innerRow.RelativeItem().Text(options[indexBirthday].Name + ":").Bold().FontColor(color);
                                    innerRow.RelativeItem(2).Text(birthday).FontColor(color);
                                });
                                innerColumn.Item().Row(innerRow =>
                                {
                                    var indexGender = options.FindIndex(x => x.Type == "Gender");
                                    if (indexGender == -1)
                                    {
                                        return;
                                    }
                                    var gender = values[indexGender]?.Value;
                                    innerRow.Spacing(5);
                                    innerRow.RelativeItem().Text(options[indexGender].Name + ":").Bold().FontColor(color);
                                    innerRow.RelativeItem(2).Text(gender).FontColor(color);
                                });
                            });
                    });
            });
        }
    }
}
