using System.Text;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Writer;

namespace API.Tests.CsvExportTests;

public class AllGroupsCsvWriterTests
{
    private static GeneratedCsvFile CreateFile(string groupName, string suffix, params string?[][] groupRows)
    {
        var document = new CsvDocument();
        document.AppendRow("Kennzahl", "Wert");
        document.AppendRow("Protokollvorlage", "Einsatzprotokoll");
        document.AppendGroupNameRow(groupName);
        document.AppendRow("Feld-ID", "feld-1");
        document.StartGroupSection();

        foreach (var row in groupRows)
        {
            document.AppendRow(row);
        }

        return document.ToFile($"{CsvDocument.SanitizeFileName(groupName)}_{suffix}");
    }

    private static string[] ReadLines(GeneratedCsvFile file)
    {
        Assert.Equal(Encoding.Unicode.GetPreamble(), file.Content.Take(2).ToArray());

        return Encoding.Unicode
            .GetString(file.Content, 2, file.Content.Length - 2)
            .Split(Environment.NewLine)
            .SkipLast(1)
            .ToArray();
    }

    [Fact]
    public void Write_PutsSharedHeaderOnceAndGroupColumnBehindWidestGroupRow()
    {
        var helfer = CreateFile(
            "Helfer vor Ort",
            "Basisstatistik.csv",
            new string?[] { "Gesamtanzahl Protokolle", "3" },
            Array.Empty<string?>(),
            new string?[] { "Protokolldatum", "Wert", "Hinweis" });
        var urd = CreateFile(
            "URD",
            "Basisstatistik.csv",
            new string?[] { "Gesamtanzahl Protokolle", "1" });

        var combined = new AllGroupsCsvWriter().Write(new[]
        {
            new AllGroupsCsvPart("Helfer vor Ort", helfer),
            new AllGroupsCsvPart("URD", urd)
        });

        Assert.Equal(
            new[]
            {
                "sep=;",
                "Kennzahl;Wert",
                "Protokollvorlage;Einsatzprotokoll",
                "Feld-ID;feld-1",
                "",
                "",
                ";;;Gruppe",
                "Gruppe: Helfer vor Ort;;;Helfer vor Ort",
                "Gesamtanzahl Protokolle;3;;Helfer vor Ort",
                ";;;Helfer vor Ort",
                "Protokolldatum;Wert;Hinweis;Helfer vor Ort",
                ";;;URD",
                "Gruppe: URD;;;URD",
                "Gesamtanzahl Protokolle;1;;URD"
            },
            ReadLines(combined));
    }

    [Fact]
    public void Write_TakesHeaderAndFileNameFromFirstRealFile_SkippingPlaceholders()
    {
        var placeholderDocument = new CsvDocument();
        placeholderDocument.AppendRow("Feld-ID", "feld-1");
        placeholderDocument.StartGroupSection();
        placeholderDocument.AppendRow("Hinweis", "fehlt");
        var placeholder = placeholderDocument.ToFile("Einsatzeinheit_Feldanalyse_feld-1.csv");

        var real = CreateFile(
            "Helfer/vor Ort",
            "Feldanalyse_Einsatzart.csv",
            new string?[] { "Gesamtanzahl Protokolle", "2" });

        var combined = new AllGroupsCsvWriter().Write(new[]
        {
            new AllGroupsCsvPart("Einsatzeinheit", placeholder, IsPlaceholder: true),
            new AllGroupsCsvPart("Helfer/vor Ort", real)
        });

        var lines = ReadLines(combined);

        Assert.Equal("Alle_Gruppen_Feldanalyse_Einsatzart.csv", combined.FileName);
        Assert.Equal("Protokollvorlage;Einsatzprotokoll", lines[2]);
        Assert.Equal("Gruppe: Einsatzeinheit;;Einsatzeinheit", lines[7]);
        Assert.Equal("Hinweis;fehlt;Einsatzeinheit", lines[8]);
        Assert.Equal(";;Helfer/vor Ort", lines[9]);
        Assert.Equal("Gruppe: Helfer/vor Ort;;Helfer/vor Ort", lines[10]);
        Assert.Equal("Gesamtanzahl Protokolle;2;Helfer/vor Ort", lines[11]);
    }

    [Fact]
    public void Write_EscapesGroupNames()
    {
        var file = CreateFile("=Gruppe; A", "Basisstatistik.csv", new string?[] { "Gesamtanzahl Protokolle", "1" });

        var combined = new AllGroupsCsvWriter().Write(new[] { new AllGroupsCsvPart("=Gruppe; A", file) });

        Assert.Equal("Gesamtanzahl Protokolle;1;\"'=Gruppe; A\"", ReadLines(combined).Last());
    }

    [Fact]
    public void Writers_KeepGroupNameRowInSingleFile()
    {
        var document = new CsvDocument();
        document.AppendGroupNameRow("URD");

        Assert.Equal(new string?[] { "Ausfüllende Gruppe", "URD" }, document.Rows[0]);
    }
}
