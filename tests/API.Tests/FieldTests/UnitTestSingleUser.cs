using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestSingleUser
{
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenNameIsNullOrWhiteSpace()
    {
        var element = new Element { Name = null!, ID = "123" };
        var singleUser = new SingleUser(element, null, null);

        var result = singleUser.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenIDIsNullOrWhiteSpace()
    {
        var element = new Element { Name = "Test", ID = null! };
        var singleUser = new SingleUser(element, null, null);

        var result = singleUser.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenOptionsIsNotNull()
    {
        var element = new Element { Name = "Test", ID = "123", Options = new List<string> { "Option1" } };
        var singleUser = new SingleUser(element, null, null);

        var result = singleUser.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenValid()
    {
        var element = new Element { Name = "Test", ID = "123" };
        var singleUser = new SingleUser(element, null, null);

        var result = singleUser.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "Test", ID = "123" };
        var singleUser = new SingleUser(element, null, null);

        var result = singleUser.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenFirstValueIsNullOrWhiteSpaceAndMendtoryNull()
    {
        var element = new Element { Name = "Test", ID = "123" };
        var filledElements = new FilledElements { Value = new List<string> { null! } };
        var singleUser = new SingleUser(element, filledElements, null);

        var result = singleUser.ValidateFilledElements();

        Assert.True(result);
    }
    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFirstValueIsNullOrWhiteSpaceAndMandatoryTrue()
    {
        var element = new Element { Name = "Test", ID = "123", Mandatory = true };
        var filledElements = new FilledElements { Value = new List<string> { null! } };
        var singleUser = new SingleUser(element, filledElements, null);

        var result = singleUser.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenValid()
    {
        var element = new Element { Name = "Test", ID = "123" };
        var filledElements = new FilledElements { Value = new List<string> { "Value1" } };
        var singleUser = new SingleUser(element, filledElements, null);

        var result = singleUser.ValidateFilledElements();

        Assert.True(result);
    }

}
