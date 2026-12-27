using API.Controllers.CsvExport.Resolver;

namespace API.Tests.CsvExportTests;

public class GroupDisplayNamesTests
{
    private static readonly Guid OvA = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000000");
    private static readonly Guid HvoA = Guid.Parse("11111111-0000-0000-0000-000000000000");
    private static readonly Guid HvoB = Guid.Parse("22222222-0000-0000-0000-000000000000");
    private static readonly Guid Urd = Guid.Parse("33333333-0000-0000-0000-000000000000");

    [Fact]
    public void Disambiguate_KeepsUniqueNamesUnchanged()
    {
        var names = new Dictionary<Guid, string> { [OvA] = "Ortsverein A", [Urd] = "URD" };

        var result = GroupDisplayNames.Disambiguate(names, new Dictionary<Guid, string>());

        Assert.Equal(names, result);
    }

    [Fact]
    public void Disambiguate_AppendsParentNameOnlyToDuplicates()
    {
        var names = new Dictionary<Guid, string>
        {
            [HvoA] = "Helfer vor Ort",
            [HvoB] = "helfer vor ort",
            [Urd] = "URD"
        };
        var parents = new Dictionary<Guid, string>
        {
            [HvoA] = "Ortsverein A",
            [HvoB] = "Ortsverein B",
            [Urd] = "Ortsverein A"
        };

        var result = GroupDisplayNames.Disambiguate(names, parents);

        Assert.Equal("Helfer vor Ort (Ortsverein A)", result[HvoA]);
        Assert.Equal("helfer vor ort (Ortsverein B)", result[HvoB]);
        Assert.Equal("URD", result[Urd]);
    }

    [Fact]
    public void Disambiguate_FallsBackToIdWhenParentDoesNotHelp()
    {
        var names = new Dictionary<Guid, string> { [HvoA] = "Helfer vor Ort", [HvoB] = "Helfer vor Ort" };
        var parents = new Dictionary<Guid, string> { [HvoA] = "Ortsverein", [HvoB] = "Ortsverein" };

        var result = GroupDisplayNames.Disambiguate(names, parents);

        Assert.Equal("Helfer vor Ort (Ortsverein) (11111111)", result[HvoA]);
        Assert.Equal("Helfer vor Ort (Ortsverein) (22222222)", result[HvoB]);
    }
}
