using HVO.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class Address(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    private readonly List<string> _address = new List<string> { "Street", "City", "ZipCode", "Country", "house number", "Addition" };

    // Only set for addresses from the address book, for example "Klinikum Musterstadt".
    private const string NameType = "Name";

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

            if (element.Options is null)
            {
                return false;
            }

            var optionClasses = convertToOptionClasses();
            var allValueClasses = convertToValueClasses();

            if (allValueClasses is null)
            {
                return false;
            }

            // Only the address book sets the name. It is allowed once and never required.
            if (allValueClasses.Count(v => v?.Type == NameType) > 1)
            {
                return false;
            }

            var valueClasses = allValueClasses.Where(v => v?.Type != NameType).ToList();

            if (optionClasses.Count != valueClasses.Count)
            {
                return false;
            }

            if (!valueClasses.All(v => optionClasses.Any(o => o.Type == v.Type)))
            {
                return false;
            }

            if (!CheckMandeatory())
            {
                return true;
            }

            // Required fields need everything except the country.
            var requiredTypes = optionClasses
                .Select(x => x.Type)
                .Where(t => !t.IsNullOrWhiteSpace())
                .Where(t => !string.Equals(t, "Country", StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .ToList();

            var valuesByType = valueClasses
                .GroupBy(v => v.Type)
                .ToDictionary(
                    g => g.Key,
                    g => g.FirstOrDefault(x => !x.Value.IsNullOrWhiteSpace())?.Value ?? ""
                );

            return requiredTypes.All(type =>
                valuesByType.TryGetValue(type, out var value) &&
                !value.IsNullOrWhiteSpace());
        }
        catch (Exception)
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
            ComposeLabelAbove(container, color, body =>
                body.Border((float)0.5)
                    .BorderColor(color)
                    .ShrinkVertical()
                    .Padding(3)
                    .Column(innerColumn =>
                    {
                        var name = values.FirstOrDefault(x => x?.Type == NameType)?.Value;
                        if (!name.IsNullOrWhiteSpace())
                        {
                            innerColumn.Item().Text(name!).Bold().FontColor(color);
                        }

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
                                    if (valuesIndexStreet != -1)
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
                    }));
        }
    }
}
