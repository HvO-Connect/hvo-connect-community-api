using System.Reflection;
using Xunit;

namespace API.Tests.Protocol;

public class EscapeForIdTests
{
    private static string CallEscape(string input)
    {
        return API.Helpers.IdEscaper.EscapeForId(input);
    }

    [Theory]
    [InlineData("ABC123", "abc123")]
    [InlineData("Ab C/\\%#?&De", "ab_c_de")]
    [InlineData("   LeadingTrailing   ", "leadingtrailing")]
    public void EscapeForId_BasicCases(string input, string expected)
    {
        var outp = CallEscape(input);
        Assert.Equal(expected, outp);
    }

    [Fact]
    public void EscapeForId_TruncatesLong()
    {
        var longInput = new string('a', 200);
        var outp = CallEscape(longInput);
        Assert.True(outp.Length <= 128);
        Assert.Equal(new string('a', 128), outp);
    }

    [Fact]
    public void DocId_Formation_IsDeterministic()
    {
        var templateId = "tmpl-42";
        var elementId = "elem-7";
        var vehicle = "Ab C/\"%#?&-X";

        var vehForId = CallEscape(vehicle);
        var docId = $"{templateId}-{elementId}-{vehForId}";

        // Same input, same id
        var vehForId2 = CallEscape(vehicle);
        var docId2 = $"{templateId}-{elementId}-{vehForId2}";
        Assert.Equal(docId, docId2);

        Assert.DoesNotContain(" ", docId);
        Assert.Contains(templateId, docId);
        Assert.Contains(elementId, docId);
    }
}
