using API.Controllers.CsvExport.Models.Internal;

namespace API.Controllers.CsvExport.Writer;

public sealed record AllGroupsCsvPart(
    string GroupName,
    GeneratedCsvFile File,
    bool IsPlaceholder = false);

// Combines the files of all groups into one file. The header is written once, followed by the rows of each group.
// Every row has the group in the last column, also empty rows. This way the filter of Excel shows exactly one group.
public sealed class AllGroupsCsvWriter
{
    private const string FileNamePrefix = "Alle_Gruppen";

    public GeneratedCsvFile Write(IReadOnlyList<AllGroupsCsvPart> parts, IReadOnlyList<string?[]>? summaryRows = null)
    {
        ArgumentNullException.ThrowIfNull(parts);

        if (parts.Count == 0)
        {
            throw new InvalidOperationException(
                "Für die Gesamtdatei wurden keine Gruppen übergeben.");
        }

        var documents = parts
            .Select(part => part.File.Document
                ?? throw new InvalidOperationException(
                    $"Die Datei '{part.File.FileName}' enthält keine CSV-Zeilen."))
            .ToList();

        var groupSections = documents
            .Select(document => document.Rows.Skip(document.GroupSectionStart).ToList())
            .ToList();

        var width = System.Math.Max(
            1,
            groupSections.SelectMany(rows => rows).Max(row => (int?)row.Count) ?? 0);

        var combined = new CsvDocument();
        var headerPart = SelectTemplatePart(parts);

        if (AppendHeader(combined, headerPart.File.Document!))
        {
            combined.AppendSectionBreak();
        }

        if (summaryRows is { Count: > 0 })
        {
            foreach (var row in summaryRows)
            {
                combined.AppendRow(row);
            }

            combined.AppendSectionBreak();
        }

        combined.AppendRow(WithGroup(Array.Empty<string?>(), width, "Gruppe"));

        for (var i = 0; i < parts.Count; i++)
        {
            var groupName = parts[i].GroupName;

            // An empty row and a title for each group. Both have the group in the last column, so that the filter of
            // Excel works.
            if (i > 0)
            {
                combined.AppendRow(WithGroup(Array.Empty<string?>(), width, groupName));
            }

            combined.AppendRow(WithGroup(new string?[] { $"Gruppe: {groupName}" }, width, groupName));

            foreach (var row in groupSections[i])
            {
                combined.AppendRow(WithGroup(row, width, groupName));
            }
        }

        return combined.ToFile($"{FileNamePrefix}_{ResolveFileNameSuffix(headerPart)}");
    }

    // Writes the header rows that are the same for all groups.
    private static bool AppendHeader(CsvDocument combined, CsvDocument header)
    {
        var appended = false;

        for (var i = 0; i < header.GroupSectionStart; i++)
        {
            if (i == header.GroupNameRowIndex)
            {
                continue;
            }

            combined.AppendRow(header.Rows[i].ToArray());
            appended = true;
        }

        return appended;
    }

    // The first real file. A placeholder does not know the name and type of the field.
    private static AllGroupsCsvPart SelectTemplatePart(IReadOnlyList<AllGroupsCsvPart> parts)
    {
        return parts.FirstOrDefault(part => !part.IsPlaceholder) ?? parts[0];
    }

    private static string?[] WithGroup(
        IReadOnlyList<string?> row,
        int width,
        string groupName)
    {
        var cells = new string?[width + 1];

        for (var i = 0; i < row.Count; i++)
        {
            cells[i] = row[i];
        }

        cells[width] = groupName;
        return cells;
    }

    // Returns the part of the file name behind the group name, for example "Feldanalyse_Einsatzart.csv".
    private static string ResolveFileNameSuffix(AllGroupsCsvPart template)
    {
        var groupPrefix = $"{CsvDocument.SanitizeFileName(template.GroupName)}_";

        return template.File.FileName.StartsWith(groupPrefix, StringComparison.Ordinal)
            ? template.File.FileName[groupPrefix.Length..]
            : template.File.FileName;
    }
}
