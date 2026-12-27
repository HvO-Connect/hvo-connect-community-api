using System.Text.RegularExpressions;

namespace API.Helpers;

public static class IdEscaper
{
    internal static readonly Regex IllegalChars = new(@"[\s/\\%#?&]+", RegexOptions.Compiled);
    internal static readonly Regex MultiUnderscore = new(@"_+", RegexOptions.Compiled);

    public static string EscapeForId(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        var trimmed = s.Trim().Normalize(System.Text.NormalizationForm.FormC).ToLowerInvariant();
        var safe = IllegalChars.Replace(trimmed, "_");
        safe = MultiUnderscore.Replace(safe, "_");
        if (safe.Length > 128) safe = safe.Substring(0, 128);
        return safe.Trim('_', '-', '.', '~');
    }
}
