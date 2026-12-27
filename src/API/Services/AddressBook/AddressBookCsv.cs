using System.Text;
using API.Data;

namespace API.Services.AddressBook;

public static class AddressBookCsv
{
    public const int MaxFileBytes = 1024 * 1024;
    public const int MaxEntries = 5000;
    private const int MaxErrors = 100;

    private const char Separator = ';';
    private static readonly char[] SeparatorCandidates = [';', '\t', ','];
    private static readonly char[] FormulaPrefixes = ['=', '+', '@'];

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);

    public static AddressBookImportResult Parse(byte[] content)
    {
        var errors = new List<AddressBookImportError>();
        var records = ReadRecords(Decode(content), errors);
        if (errors.Count > 0)
            return new AddressBookImportResult([], errors);

        var headerIndex = records.FindIndex(r => !IsBlank(r.Fields));
        if (headerIndex < 0)
            return new AddressBookImportResult([], [new AddressBookImportError(null, null, AddressBookImportError.EmptyFile)]);

        var columns = MapHeader(records[headerIndex], errors);
        if (errors.Count > 0)
            return new AddressBookImportResult([], errors);

        var entries = new List<AddressBookEntry>();
        foreach (var record in records.Skip(headerIndex + 1))
        {
            // Excel keeps empty rows (";;;;;;;").
            if (IsBlank(record.Fields))
                continue;

            if (entries.Count == MaxEntries)
            {
                errors.Add(new AddressBookImportError(null, null, AddressBookImportError.TooManyRows, MaxEntries));
                break;
            }

            var entry = ReadEntry(record, columns, entries.Count, errors);
            if (entry is not null)
                entries.Add(entry);

            if (errors.Count >= MaxErrors)
                break;
        }

        return errors.Count > 0
            ? new AddressBookImportResult([], errors)
            : new AddressBookImportResult(entries, []);
    }

    private static string Decode(byte[] content)
    {
        if (content is [0xEF, 0xBB, 0xBF, ..])
            return Encoding.UTF8.GetString(content, 3, content.Length - 3);
        if (content is [0xFF, 0xFE, ..])
            return Encoding.Unicode.GetString(content, 2, content.Length - 2);

        try
        {
            return StrictUtf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return (CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1).GetString(content);
        }
    }

    private sealed record CsvRecord(int Line, List<string> Fields);

    private static List<CsvRecord> ReadRecords(string text, List<AddressBookImportError> errors)
    {
        var separator = DetectSeparator(text);
        var records = new List<CsvRecord>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var line = 1;
        var recordLine = 1;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (c == '"' && field.Length == 0)
            {
                i = ReadQuoted(text, i + 1, field, ref line);
                if (i < 0)
                {
                    errors.Add(new AddressBookImportError(recordLine, null, AddressBookImportError.UnterminatedQuote));
                    return records;
                }
            }
            else if (c == separator)
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                fields.Add(field.ToString());
                field.Clear();
                records.Add(new CsvRecord(recordLine, fields));
                fields = [];
                line++;
                recordLine = line;
            }
            else
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || fields.Count > 0)
        {
            fields.Add(field.ToString());
            records.Add(new CsvRecord(recordLine, fields));
        }

        return records;
    }

    private static int ReadQuoted(string text, int start, StringBuilder field, ref int line)
    {
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] != '"')
            {
                if (text[i] == '\n') line++;
                field.Append(text[i]);
            }
            else if (i + 1 < text.Length && text[i + 1] == '"')
            {
                field.Append('"');
                i++;
            }
            else
            {
                return i;
            }
        }

        return -1;
    }

    private static char DetectSeparator(string text)
    {
        var end = text.IndexOfAny(['\r', '\n']);
        var header = end < 0 ? text : text[..end];
        return SeparatorCandidates.OrderByDescending(s => header.Count(c => c == s)).First();
    }

    private static Dictionary<AddressBookColumn, int> MapHeader(CsvRecord header, List<AddressBookImportError> errors)
    {
        var columns = new Dictionary<AddressBookColumn, int>();
        for (var index = 0; index < header.Fields.Count; index++)
        {
            var name = header.Fields[index].Trim();
            if (name.Length == 0)
                continue; // Separator after the last column

            var column = AddressBookColumn.All.FirstOrDefault(c => string.Equals(c.Header, name, StringComparison.OrdinalIgnoreCase));
            if (column is null)
                errors.Add(new AddressBookImportError(header.Line, name, AddressBookImportError.UnknownColumn));
            else if (!columns.TryAdd(column, index))
                errors.Add(new AddressBookImportError(header.Line, column.Header, AddressBookImportError.DuplicateColumn));
        }

        foreach (var missing in AddressBookColumn.All.Where(c => c.Required && !columns.ContainsKey(c)))
            errors.Add(new AddressBookImportError(header.Line, missing.Header, AddressBookImportError.MissingColumn));

        return columns;
    }

    private static AddressBookEntry? ReadEntry(CsvRecord record, Dictionary<AddressBookColumn, int> columns, int position,
        List<AddressBookImportError> errors)
    {
        var errorCount = errors.Count;

        if (record.Fields.Where((value, index) => !columns.ContainsValue(index) && !string.IsNullOrWhiteSpace(value)).Any())
        {
            errors.Add(new AddressBookImportError(record.Line, null, AddressBookImportError.TooManyColumns));
            return null;
        }

        string? Value(AddressBookColumn column)
        {
            if (!columns.TryGetValue(column, out var index) || index >= record.Fields.Count)
                return null;

            var value = record.Fields[index].Trim();
            if (value.Length == 0)
                return null;

            if (value.Length > column.MaxLength)
                errors.Add(new AddressBookImportError(record.Line, column.Header, AddressBookImportError.TooLong, column.MaxLength));
            else if (FormulaPrefixes.Contains(value[0]))
                errors.Add(new AddressBookImportError(record.Line, column.Header, AddressBookImportError.Formula));

            return value;
        }

        string Required(AddressBookColumn column)
        {
            var value = Value(column);
            if (value is null)
                errors.Add(new AddressBookImportError(record.Line, column.Header, AddressBookImportError.Required));
            return value ?? string.Empty;
        }

        var entry = new AddressBookEntry
        {
            Position = position,
            Name = Required(AddressBookColumn.Name),
            Category = Value(AddressBookColumn.Category),
            Street = Required(AddressBookColumn.Street),
            HouseNumber = Value(AddressBookColumn.HouseNumber),
            ZipCode = Required(AddressBookColumn.ZipCode),
            City = Required(AddressBookColumn.City),
            Country = Value(AddressBookColumn.Country),
        };

        return errors.Count == errorCount ? entry : null;
    }

    private static bool IsBlank(List<string> fields) => fields.All(string.IsNullOrWhiteSpace);

    public static byte[] Write(IEnumerable<AddressBookEntry> entries)
    {
        var sb = new StringBuilder();
        AppendRow(sb, AddressBookColumn.All.Select(c => c.Header));

        foreach (var e in entries)
            AppendRow(sb, [e.Name, e.Category, e.Street, e.HouseNumber, e.ZipCode, e.City, e.Country]);

        // With a BOM, Excel shows umlauts correctly.
        return [.. Utf8WithBom.GetPreamble(), .. Utf8WithBom.GetBytes(sb.ToString())];
    }

    private static void AppendRow(StringBuilder sb, IEnumerable<string?> values)
    {
        sb.AppendJoin(Separator, values.Select(Escape));
        sb.Append("\r\n");
    }

    private static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return value.IndexOfAny([Separator, '"', '\r', '\n']) >= 0
            ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : value;
    }
}
