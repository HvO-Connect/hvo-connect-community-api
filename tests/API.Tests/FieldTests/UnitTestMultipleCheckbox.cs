using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestMultipleCheckbox
{
    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenOptionsAreValid()
    {
        var element = new Element { Name = "Test", ID = "mcb-1", Options = new List<string> { "Frage 1", "Frage 2" } };
        var field = new MultipleCheckbox(element, null, false);

        var result = field.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsValid()
    {
        var element = new Element { Name = "Test", ID = "mcb-1", Options = new List<string> { "Frage 1", "Frage 2" } };
        var filledElement = new FilledElements { Value = new List<string> { "Frage 1" } };
        var field = new MultipleCheckbox(element, filledElement, false);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsInvalid()
    {
        var element = new Element { Name = "Test", ID = "mcb-1", Options = new List<string> { "Frage 1", "Frage 2" } };
        var filledElement = new FilledElements { Value = new List<string> { "Unknown" } };
        var field = new MultipleCheckbox(element, filledElement, false);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "Test", ID = "mcb-1", Options = new List<string> { "Frage 1", "Frage 2" } };
        var field = new MultipleCheckbox(element, null, false);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFilledElementIsEmptyString()
    {
        var element = new Element { Name = "Test", ID = "mcb-1", Options = new List<string> { "Frage 1", "Frage 2" } };
        var filledElement = new FilledElements { Value = new List<string> { "" } };
        var field = new MultipleCheckbox(element, filledElement, false);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_Mandatory_AllOptionsSelected_ReturnsTrue()
    {
        var element = new Element { Name = "Test", ID = "mcb-1", Options = new List<string> { "A", "B" }, Mandatory = true };
        var filledElement = new FilledElements { Value = new List<string> { "A", "B" } };
        var field = new MultipleCheckbox(element, filledElement, false);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_Mandatory_MissingOption_ReturnsFalse()
    {
        var element = new Element { Name = "Test", ID = "mcb-1", Options = new List<string> { "A", "B" }, Mandatory = true };
        var filledElement = new FilledElements { Value = new List<string> { "A" } };
        var field = new MultipleCheckbox(element, filledElement, false);

        var result = field.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_NonMandatory_SubsetSelected_ReturnsTrue()
    {
        var element = new Element { Name = "Test", ID = "mcb-1", Options = new List<string> { "A", "B", "C" }, Mandatory = false };
        var filledElement = new FilledElements { Value = new List<string> { "B" } };
        var field = new MultipleCheckbox(element, filledElement, false);

        var result = field.ValidateFilledElements();

        Assert.True(result);
    }
}
