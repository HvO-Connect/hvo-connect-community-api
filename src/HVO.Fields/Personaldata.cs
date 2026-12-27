using System.Text.Json;
using System.Text.RegularExpressions;
using HVO.Domain;
using HVO.Domain.Data;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HVO.Fields;

public class Personaldata(Element element, FilledElements? filledElement, bool? draft) : Fields(element, filledElement, draft)
{
    private const string InsuranceNameType = "InsuranceName";
    private const string SelfPayerType = "SelfPayer";

    private static readonly List<string> PersonalDataTypes = ["Firstname", "Lastname", "Birthday", "Gender"];
    // Entered by hand or read from the health insurance card
    private static readonly List<string> AddressTypes = ["Street", "HouseNumber", "ZipCode", "City"];
    private static readonly List<string> InsuranceTypes = [InsuranceNameType, "InsuranceIk", "InsuranceNumber"];

    // Also the order in the PDF
    private static readonly List<string> AllTypes = [..PersonalDataTypes, ..AddressTypes, SelfPayerType, ..InsuranceTypes];

    // Needed in a required field if the template contains them
    private static readonly List<string> MandatoryTypes = ["Firstname", "Lastname", InsuranceNameType];

    // Checked with Regexes
    private static readonly List<string> RegexValidatedTypes = ["Gender", "InsuranceIk", "InsuranceNumber"];

    public override string Type => "Personaldata";
    public override bool ValidateTemplate()
    {
        try
        {
            if (element.Options is null)
            {
                return false;
            }
            var types = convertToOptionClasses().Select(x => x.Type).ToList();
            if (types.Distinct().Count() != types.Count || !types.All(AllTypes.Contains))
            {
                return false;
            }
            // Card data and self-payer need the name of the insurance in the template.
            return !types.Any(type => type == SelfPayerType || InsuranceTypes.Contains(type))
                   || types.Contains(InsuranceNameType);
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
            if (filledElement.Value.All(v => v.IsNullOrWhiteSpace()))
            {
                return !CheckMandeatory();
            }
            List<ValueClass> valueClasses = filledElement.Value
                .Select(jsonString => JsonSerializer.Deserialize<ValueClass>(jsonString!)).ToList()!;

            var optionClasses = convertToOptionClasses();
            if (optionClasses.Count != valueClasses.Count)
            {
                return false;
            }
            if (!valueClasses.First().Name.IsNullOrWhiteSpace()
                && !valueClasses.All(x => optionClasses.Any(option => option.Name == x.Name)))
            {
                return false;
            }

            var filledValues = valueClasses.Where(x => !x.Value.IsNullOrWhiteSpace()).ToList();
            if (!filledValues.All(x => optionClasses.Any(option => option.Type == x.Type) && MatchesRegex(x)))
            {
                return false;
            }
            if (filledValues.Any(x => x.Type == SelfPayerType && !bool.TryParse(x.Value, out _)))
            {
                return false;
            }

            return !CheckMandeatory() || IsMandatorySatisfied(optionClasses, filledValues);
        }
        catch (Exception e)
        {
            return false;
        }
    }

    private static bool MatchesRegex(ValueClass value)
    {
        if (!RegexValidatedTypes.Contains(value.Type))
        {
            return true;
        }
        var regex = Regexes.GetRegexes().Single(r => r.Name == value.Type);
        return Regex.IsMatch(value.Value, regex.Regex);
    }

    private static bool IsMandatorySatisfied(List<OptionClass> optionClasses, List<ValueClass> filledValues)
    {
        var selfPayer = IsSelfPayer(filledValues);
        var requiredTypes = MandatoryTypes
            .Where(type => optionClasses.Any(option => option.Type == type))
            .Where(type => !(selfPayer && type == InsuranceNameType))
            .ToList();
        // Without these options, one value is enough.
        if (requiredTypes.Count == 0)
        {
            return filledValues.Count > 0;
        }
        return requiredTypes.All(type => filledValues.Any(x => x.Type == type));
    }

    public override void Compose(IContainer container, Color color)
    {
        if (filledElement is { Value: not null } && element is { Options: not null })
        {
            var options = convertToOptionClasses();
            var values = convertToValueClasses();
            var selfPayer = IsSelfPayer(values);
            ComposeLabelAbove(container, color, body =>
                body.Border((float)0.5)
                    .BorderColor(Colors.Black)
                    .ShrinkVertical()
                    .Padding(3)
                    .Column(innerColumn =>
                    {
                        foreach (var type in AllTypes)
                        {
                            var index = options.FindIndex(x => x.Type == type);
                            if (index == -1)
                            {
                                continue;
                            }
                            // Self-payers have no card data.
                            if (selfPayer ? InsuranceTypes.Contains(type) : type == SelfPayerType)
                            {
                                continue;
                            }
                            var value = FormatValue(type, values.ElementAtOrDefault(index)?.Value);
                            innerColumn.Item().Row(innerRow =>
                            {
                                innerRow.Spacing(5);
                                innerRow.RelativeItem().Text(options[index].Name + ":").Bold().FontColor(color);
                                innerRow.RelativeItem(2).Text(value).FontColor(color);
                            });
                        }
                    }));
        }
    }

    private string? FormatValue(string type, string? raw) => type switch
    {
        "Birthday" => FormatBirthday(raw),
        "Gender" => FormatGender(raw),
        SelfPayerType => Loc("PERSONALDATA_SELFPAYER_YES"),
        _ => raw
    };

    private static bool IsSelfPayer(IEnumerable<ValueClass?> values) =>
        values.Any(x => x?.Type == SelfPayerType && bool.TryParse(x.Value, out var selfPayer) && selfPayer);

    // Unknown values of older protocols are shown unchanged.
    private string? FormatGender(string? raw) => raw switch
    {
        "M" => Loc("PERSONALDATA_GENDER_M"),
        "W" => Loc("PERSONALDATA_GENDER_W"),
        _ => raw
    };

    private static string FormatBirthday(string? raw)
    {
        if (raw.IsNullOrWhiteSpace())
        {
            return raw ?? string.Empty;
        }
        return LocalDateTimeParser.DisplayDate(raw);
    }
}
