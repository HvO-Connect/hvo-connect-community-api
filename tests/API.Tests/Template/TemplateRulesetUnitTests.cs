using System.Text.Json;
using HVO.Domain;
using HVO.Fields;
using Xunit;

namespace API.Tests;

public class TemplateRulesetUnitTests
{
    [Fact]
    public void CheckMandatory_Consider_MandatoryDeactivatedByRuleset()
    {
        var element = new Element
        {
            Name = "Target",
            ID = "uid-field-1",
            Type = "Text",
            Mandatory = true,
            AbleToDeactivateMandatory = true
        };

        var filled = new FilledElements
        {
            ID = "uid-field-1",
            Value = new List<string?>(),
            DeactivateMandatory = false,
            MandatoryDeactivatedByRuleset = true
        };

        var field = new Text(element, filled, draft: false);
        Assert.False(field.CheckMandeatory());
    }

    [Fact]
    public void FilledElements_Serialization_Preserves_MandatoryDeactivatedByRuleset()
    {
        var filled = new FilledElements
        {
            ID = "uid-field-1",
            Value = new List<string?> { null },
            DeactivateMandatory = false,
            MandatoryDeactivatedByRuleset = true,
            History = new List<FilledElementHistory>
            {
                new FilledElementHistory
                {
                    Value = new List<string?> { "a" },
                    DeactivateMandatory = false,
                    MandatoryDeactivatedByRuleset = true,
                    ModifiedAt = System.DateTime.UtcNow,
                    ModifiedBy = "tester"
                }
            }
        };

        var json = JsonSerializer.Serialize(filled);
        var des = JsonSerializer.Deserialize<FilledElements>(json);
        Assert.NotNull(des);
        Assert.True(des!.MandatoryDeactivatedByRuleset == true);
        Assert.NotNull(des.History);
        Assert.Single(des.History!);
        Assert.True(des.History!.First().MandatoryDeactivatedByRuleset == true);
    }
}
