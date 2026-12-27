using System.Text;
using API.Controllers.CsvExport.Models.Internal;

namespace API.Controllers.CsvExport.Writer;

// Builds a CSV file row by row. The rows are kept as cells, so that AllGroupsCsvWriter can use them too.
public sealed class CsvDocument
{
    private readonly List<string?[]> _rows = new();

    public IReadOnlyList<IReadOnlyList<string?>> Rows => _rows;

    public int GroupSectionStart { get; private set; }

    public int? GroupNameRowIndex { get; private set; }

    public void AppendRow(params string?[] values)
    {
        _rows.Add(values);
    }

    public void AppendGroupNameRow(string groupName)
    {
        GroupNameRowIndex = _rows.Count;
        AppendRow("Ausfüllende Gruppe", groupName);
    }

    public void StartGroupSection()
    {
        GroupSectionStart = _rows.Count;
    }

    public void AppendSectionBreak()
    {
        _rows.Add(Array.Empty<string?>());
        _rows.Add(Array.Empty<string?>());
    }

    public GeneratedCsvFile ToFile(string fileName)
    {
        return new GeneratedCsvFile(
            FileName: fileName,
            Content: ToContent(),
            Document: this);
    }

    private byte[] ToContent()
    {
        var builder = new StringBuilder();

        // Tells Excel to use the semicolon as separator, independent of the Windows settings.
        builder.AppendLine("sep=;");

        foreach (var row in _rows)
        {
            builder.AppendLine(
                string.Join(
                    ";",
                    row.Select(EscapeCsvValue)));
        }

        // UTF-16 instead of UTF-8, because Excel recognizes it more reliably. Otherwise umlauts can be broken.
        return Encoding.Unicode
            .GetPreamble()
            .Concat(Encoding.Unicode.GetBytes(builder.ToString()))
            .ToArray();
    }

    private static string EscapeCsvValue(string? value)
    {
        value ??= string.Empty;

        if (StartsWithFormulaTrigger(value))
        {
            value = "'" + value;
        }

        if (value.Contains(';') ||
            value.Contains(',') ||
            value.Contains('"') ||
            value.Contains('\r') ||
            value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return value;
    }

    private static bool StartsWithFormulaTrigger(string value)
    {
        return value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r';
    }

    public static string SanitizeFileName(string value)
    {
        var invalidCharacters = Path.GetInvalidFileNameChars();

        var sanitized = new string(
            value
                .Select(character =>
                    invalidCharacters.Contains(character)
                        ? '_'
                        : character)
                .ToArray());

        return string.IsNullOrWhiteSpace(sanitized)
            ? "Unbenannt"
            : sanitized.Trim();
    }
}
