using HVO.Domain;
using Quartz.Util;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class Address(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    private readonly List<string> _address = new List<string> { "Street", "City", "ZipCode", "Country", "house number", "Addition" };

    public override string Type => "Address";
    public override bool ValidateTemplate()
    {
        try
        {
            if (element.Options is null)
            {
                return false;
            }
            if (element.Options.Count > _address.Count)
            {
                return false;
            }
            var optionClasses = convertToOptionClasses();
            return optionClasses.All(x => _address.Contains(x.Type));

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

            List<ValueClass> valueClasses = convertToValueClasses()!;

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

            return valueClasses.All(x => (!x.Value.IsNullOrWhiteSpace() || !CheckMandeatory()) && optionClasses.Any(option => option.Type == x.Type));

        }
        catch (Exception e)
        {
            return false;
        }
    }

    public override void Compose(IContainer container, Color color)
    {
        if (element.Options == null)
        {
            return;
        }

        var options = convertToOptionClasses();
        var values = convertToValueClasses();
        if (filledElement is { Value: not null })
        {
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
                            .Column(innerColumn =>
                            {
                                innerColumn.Item()
                                    .Row(innerRow =>
                                    {
                                        var street = "";
                                        var indexStreet = options.FindIndex(x => x.Type == "Street");
                                        var indexHouseNumber = options.FindIndex(x => x.Type == "house number");
                                        var indexAddition = options.FindIndex(x => x.Type == "Addition");
                                        if (indexStreet != -1)
                                        {
                                            var valuesIndexStreet = values.FindIndex(x => x.Type == "Street");
                                            if(valuesIndexStreet != -1)
                                            {
                                                street = values[valuesIndexStreet]?.Value;
                                            }
                                        }

                                        if (indexHouseNumber != -1)
                                        {
                                            var valuesIndexHouseNumber = values.FindIndex(x => x.Type == "house number");
                                            if (valuesIndexHouseNumber != -1)
                                            {
                                                street += " " + values[valuesIndexHouseNumber]?.Value;
                                            }

                                        }

                                        if (indexAddition != -1)
                                        {
                                            var valuesIndexAddition = values.FindIndex(x => x.Type == "Addition");
                                            if (valuesIndexAddition != -1)
                                            {
                                                street += " " + values[valuesIndexAddition]?.Value;
                                            }
                                        }

                                        innerRow.RelativeItem(2).Text(street).FontColor(color);
                                    });
                                innerColumn.Item()
                                    .Row(innerRow =>
                                    {
                                        var city = "";
                                        var indexCity = options.FindIndex(x => x.Type == "City");
                                        var indexZipCode = options.FindIndex(x => x.Type == "ZipCode");
                                        var indexCountry = options.FindIndex(x => x.Type == "Country");

                                        if (indexZipCode != -1)
                                        {
                                            var valuesIndexZipCode = values.FindIndex(x => x.Type == "ZipCode");
                                            if (valuesIndexZipCode != -1)
                                            {
                                                city += values[valuesIndexZipCode]?.Value;
                                            }
                                        }

                                        if (indexCity != -1)
                                        {
                                            var valuesIndexCity = values.FindIndex(x => x.Type == "City");
                                            if (valuesIndexCity != -1)
                                            {
                                                city += " " + values[valuesIndexCity]?.Value;
                                            }
                                        }

                                        if (indexCountry != -1)
                                        {
                                            if (options.FindIndex(x => x.Type == "Country") != -1)
                                            {
                                                var valuesIndexCountry = values.FindIndex(x => x.Type == "Country");
                                                if (valuesIndexCountry != -1)
                                                {
                                                    city += ", " + values[valuesIndexCountry]?.Value;
                                                }
                                            }
                                        }

                                        innerRow.RelativeItem(2).Text(city).FontColor(color);
                                    });
                            });
                    });
            });
        }
    }
}
