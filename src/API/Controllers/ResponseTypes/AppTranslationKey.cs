using System.Text;

namespace API.Controllers.ResponseTypes;

// Converts the keys of the server (VASC_LOC_RADIAL_ARTERY) to the keys of the app
// (vascularAccessLocationRadialArtery).
public static class AppTranslationKey
{
    private static readonly Dictionary<string, string> SegmentNames = new(StringComparer.Ordinal)
    {
        ["VASC"] = "vascularAccess",
        ["BGA"] = "bloodGas",
        ["LOC"] = "Location",
        ["COL"] = "Column",
        ["PARAM"] = "Parameter",
    };

    public static string FromResxKey(string resxKey)
    {
        var builder = new StringBuilder();
        foreach (var segment in resxKey.Split('_', StringSplitOptions.RemoveEmptyEntries))
        {
            if (SegmentNames.TryGetValue(segment, out var name))
                builder.Append(name);
            else
                builder.Append(char.ToUpperInvariant(segment[0])).Append(segment[1..].ToLowerInvariant());
        }

        builder[0] = char.ToLowerInvariant(builder[0]);
        return builder.ToString();
    }
}
