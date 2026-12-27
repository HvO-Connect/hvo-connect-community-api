using System.Diagnostics.CodeAnalysis;

namespace HVO.Domain;

public static class StringExtensions
{
    public static bool IsNullOrWhiteSpace([NotNullWhen(false)] this string? value) => string.IsNullOrWhiteSpace(value);
}
