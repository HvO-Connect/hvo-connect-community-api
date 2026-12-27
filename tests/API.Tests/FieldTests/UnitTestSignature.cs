using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestSignature
{
    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenNameAndIdAreEmpty()
    {
        var element = new Element { Name = " ", ID = " " };
        var signature = new Signature(element, null, null);

        var result = signature.ValidateTemplate();

        Assert.False(result);
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenNameIsSet()
    {
        var element = new Element { Name = "Sign" };
        var signature = new Signature(element, null, null);

        var result = signature.ValidateTemplate();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenFilledElementIsNull()
    {
        var element = new Element { Name = "Sign" };
        var signature = new Signature(element, null, null);

        var result = signature.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_ForPlainBase64()
    {
        var element = new Element { Name = "Sign" };
        var sampleBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR4nGNgYAAAAAMAASsJTYQAAAAASUVORK5CYII=";
        var filled = new FilledElements { Value = new List<string> { sampleBase64 } };
        var signature = new Signature(element, filled, null);

        var result = signature.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_ForDataUrlPrefix()
    {
        var element = new Element { Name = "Sign" };
        var sampleBase64 = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR4nGNgYAAAAAMAASsJTYQAAAAASUVORK5CYII=";
        var filled = new FilledElements { Value = new List<string> { sampleBase64 } };
        var signature = new Signature(element, filled, null);

        var result = signature.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_ForInvalidBase64()
    {
        var element = new Element { Name = "Sign" };
        var filled = new FilledElements { Value = new List<string> { "not-base64" } };
        var signature = new Signature(element, filled, null);

        var result = signature.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldRespectMandatory()
    {
        var element = new Element { Name = "Sign", Mandatory = true };
        var filled = new FilledElements { Value = new List<string> { " " } };
        var signature = new Signature(element, filled, null);

        var result = signature.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_ForPackedJsonValid()
    {
        var element = new Element { Name = "Sign" };
        var packed = "{\"w\":8,\"h\":1,\"b\":\"AQ==\"}";
        var filled = new FilledElements { Value = new List<string> { packed } };
        var signature = new Signature(element, filled, null);

        var result = signature.ValidateFilledElements();

        Assert.True(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_ForPackedJson_InvalidBase64()
    {
        var element = new Element { Name = "Sign" };
        var packed = "{\"w\":8,\"h\":1,\"b\":\"not-base64\"}";
        var filled = new FilledElements { Value = new List<string> { packed } };
        var signature = new Signature(element, filled, null);

        var result = signature.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_ForPackedJson_ZeroOrNegativeDims()
    {
        var element = new Element { Name = "Sign" };
        var packed = "{\"w\":0,\"h\":10,\"b\":\"AQ==\"}";
        var filled = new FilledElements { Value = new List<string> { packed } };
        var signature = new Signature(element, filled, null);

        var result = signature.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_ForPackedJson_Oversized()
    {
        var element = new Element { Name = "Sign" };
        // 500000 pixels, the limit is 409600
        var packed = "{\"w\":1000,\"h\":500,\"b\":\"AQ==\"}";
        var filled = new FilledElements { Value = new List<string> { packed } };
        var signature = new Signature(element, filled, null);

        var result = signature.ValidateFilledElements();

        Assert.False(result);
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_ForPackedJson_TooShortBytes()
    {
        var element = new Element { Name = "Sign" };
        // 256 pixels need 32 bytes, but there is only one
        var packed = "{\"w\":16,\"h\":16,\"b\":\"AQ==\"}";
        var filled = new FilledElements { Value = new List<string> { packed } };
        var signature = new Signature(element, filled, null);

        var result = signature.ValidateFilledElements();

        Assert.False(result);
    }
}
