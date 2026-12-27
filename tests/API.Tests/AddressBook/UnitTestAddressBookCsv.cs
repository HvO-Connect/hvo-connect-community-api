using System.Text;
using API.Services.AddressBook;

namespace API.Tests.AddressBook;

public class UnitTestAddressBookCsv
{
    private const string Header = "Name;Category;Street;HouseNumber;ZipCode;City;Country";

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static AddressBookImportResult ParseLines(params string[] lines) => AddressBookCsv.Parse(Utf8(string.Join("\r\n", lines)));

    private static void AssertSingleError(AddressBookImportResult result, string code, int? line = null, string? column = null)
    {
        Assert.False(result.IsValid);
        Assert.Empty(result.Entries);
        var error = Assert.Single(result.Errors);
        Assert.Equal(code, error.Code);
        if (line is not null) Assert.Equal(line, error.Line);
        if (column is not null) Assert.Equal(column, error.Column);
    }

    [Fact]
    public void Parse_ReadsTemplateRows_InFileOrder()
    {
        var result = ParseLines(Header,
            "Klinikum Musterstadt;Krankenhaus;Musterstraße;1;12345;Musterstadt;Deutschland",
            "Haus Sonnenblick;Pflegeheim;Bergweg;7;54321;Beispielhausen;");

        Assert.True(result.IsValid);
        Assert.Equal(2, result.Entries.Count);

        var first = result.Entries[0];
        Assert.Equal(("Klinikum Musterstadt", "Krankenhaus", "Musterstraße", "1"), (first.Name, first.Category, first.Street, first.HouseNumber));
        Assert.Equal(("12345", "Musterstadt", "Deutschland"), (first.ZipCode, first.City, first.Country));
        Assert.Equal(0, first.Position);

        var second = result.Entries[1];
        Assert.Null(second.Country);
        Assert.Equal(1, second.Position);
    }

    [Fact]
    public void Parse_EmptyCategory_IsStoredAsNull()
    {
        var result = ParseLines(Header, "Sportplatz;;Am Sportpark;3;12345;Musterstadt;Deutschland");
        Assert.Null(Assert.Single(result.Entries).Category);
    }

    [Fact]
    public void Parse_TrimsValues()
    {
        var result = ParseLines(Header, "  Klinikum  ; Krankenhaus ;Musterstraße ; 1;12345 ;Musterstadt;");
        var entry = Assert.Single(result.Entries);
        Assert.Equal(("Klinikum", "Krankenhaus", "Musterstraße", "1", "12345"), (entry.Name, entry.Category, entry.Street, entry.HouseNumber, entry.ZipCode));
    }

    [Fact]
    public void Parse_OnlyRequiredColumns_AnyOrder_CaseInsensitive()
    {
        var result = ParseLines("city;ZIPCODE;Street;name", "Musterstadt;12345;Musterstraße;Klinikum");
        var entry = Assert.Single(result.Entries);
        Assert.Equal(("Klinikum", "Musterstraße", "12345", "Musterstadt"), (entry.Name, entry.Street, entry.ZipCode, entry.City));
        Assert.Null(entry.HouseNumber);
    }

    [Fact]
    public void Parse_QuotedValues_WithSeparatorQuotesAndLineBreaks()
    {
        var result = ParseLines(Header,
            "\"Sportplatz \"\"Grüne Wiese\"\"\";;\"Am Sportpark; Eingang Nord\";3;12345;Musterstadt;",
            "\"Klinikum\nNord\";;Weg;1;12345;Stadt;",
            "Letzter;;Weg;1;12345;Stadt;");

        Assert.True(result.IsValid);
        Assert.Equal("Sportplatz \"Grüne Wiese\"", result.Entries[0].Name);
        Assert.Equal("Am Sportpark; Eingang Nord", result.Entries[0].Street);
        Assert.Equal("Klinikum\nNord", result.Entries[1].Name);
        Assert.Equal(3, result.Entries.Count);
    }

    [Theory]
    [InlineData(",")]
    [InlineData("\t")]
    public void Parse_DetectsCommaAndTabSeparator(string separator)
    {
        var result = ParseLines(Header.Replace(";", separator, StringComparison.Ordinal),
            string.Join(separator, "Klinikum", "", "Musterstraße", "1", "12345", "Musterstadt", ""));
        Assert.Equal("Musterstraße", Assert.Single(result.Entries).Street);
    }

    [Fact]
    public void Parse_SkipsEmptyRows_AndTrailingSeparators()
    {
        var result = ParseLines(Header + ";", ";;;;;;;", "Klinikum;;Weg;1;12345;Stadt;;;", "", ";;;;;;;;");
        Assert.True(result.IsValid);
        Assert.Single(result.Entries);
    }

    [Fact]
    public void Parse_EmptyFileWithHeaderOnly_IsAValidEmptyBook()
    {
        var result = ParseLines(Header);
        Assert.True(result.IsValid);
        Assert.Empty(result.Entries);
    }

    [Fact]
    public void Parse_Utf8WithBom()
    {
        var bytes = new UTF8Encoding(true).GetPreamble().Concat(Utf8($"{Header}\r\nKlinik Süd;;Straße;1;12345;Köln;")).ToArray();
        var entry = Assert.Single(AddressBookCsv.Parse(bytes).Entries);
        Assert.Equal(("Klinik Süd", "Straße", "Köln"), (entry.Name, entry.Street, entry.City));
    }

    [Fact]
    public void Parse_Windows1252_FromExcelPlainCsv()
    {
        var bytes = CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes($"{Header}\r\nKlinik Süd – Haus 2;;Straße;1;12345;Köln;");
        var entry = Assert.Single(AddressBookCsv.Parse(bytes).Entries);
        Assert.Equal(("Klinik Süd – Haus 2", "Straße", "Köln"), (entry.Name, entry.Street, entry.City));
    }

    [Fact]
    public void Parse_Utf16_FromExcelUnicodeText()
    {
        var text = $"{Header.Replace(";", "\t", StringComparison.Ordinal)}\r\nКлініка\t\tВулиця\t1\t12345\tКиїв\tУкраїна";
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray();
        var entry = Assert.Single(AddressBookCsv.Parse(bytes).Entries);
        Assert.Equal(("Клініка", "Київ", "Україна"), (entry.Name, entry.City, entry.Country));
    }

    [Fact]
    public void Parse_EmptyFile_IsRejected()
    {
        AssertSingleError(AddressBookCsv.Parse([]), AddressBookImportError.EmptyFile);
        AssertSingleError(ParseLines("", ";;;"), AddressBookImportError.EmptyFile);
    }

    [Fact]
    public void Parse_MissingRequiredColumn_IsRejected()
    {
        AssertSingleError(ParseLines("Name;Street;City", "Klinikum;Weg;Stadt"), AddressBookImportError.MissingColumn, line: 1, column: "ZipCode");
    }

    [Fact]
    public void Parse_UnknownAndDuplicateColumns_AreRejected()
    {
        AssertSingleError(ParseLines(Header + ";Telefon", "Klinikum;;Weg;1;12345;Stadt;;0123"), AddressBookImportError.UnknownColumn, column: "Telefon");
        AssertSingleError(ParseLines(Header + ";city", "Klinikum;;Weg;1;12345;Stadt;;Stadt"), AddressBookImportError.DuplicateColumn, column: "City");
    }

    [Fact]
    public void Parse_ValueOutsideTheColumns_IsRejected()
    {
        AssertSingleError(ParseLines(Header, "Klinikum;;Weg;1;12345;Stadt;;verrutscht"), AddressBookImportError.TooManyColumns, line: 2);
    }

    [Theory]
    [InlineData(";;Weg;1;12345;Stadt;", "Name")]
    [InlineData("Klinikum;;;1;12345;Stadt;", "Street")]
    [InlineData("Klinikum;;Weg;1;  ;Stadt;", "ZipCode")]
    [InlineData("Klinikum;;Weg;1;12345;;", "City")]
    public void Parse_MissingRequiredValue_IsRejectedWithLineAndColumn(string row, string column)
    {
        AssertSingleError(ParseLines(Header, "Gut;;Weg;1;12345;Stadt;", row), AddressBookImportError.Required, line: 3, column: column);
    }

    [Fact]
    public void Parse_TooLongValue_ReportsTheLimit()
    {
        var result = ParseLines(Header, $"Klinikum;;Weg;{new string('1', 21)};12345;Stadt;");
        AssertSingleError(result, AddressBookImportError.TooLong, line: 2, column: "HouseNumber");
        Assert.Equal(20, result.Errors[0].Limit);
    }

    [Theory]
    [InlineData("=HYPERLINK(\"http://evil\")")]
    [InlineData("+49 123")]
    [InlineData("@SUM(A1)")]
    public void Parse_ExcelFormula_IsRejected(string value)
    {
        AssertSingleError(ParseLines(Header, $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\";;Weg;1;12345;Stadt;"),
            AddressBookImportError.Formula, column: "Name");
    }

    [Fact]
    public void Parse_UnterminatedQuote_IsRejected()
    {
        AssertSingleError(ParseLines(Header, "Gut;;Weg;1;12345;Stadt;", "\"Klinikum;;Weg;1;12345;Stadt;"),
            AddressBookImportError.UnterminatedQuote, line: 3);
    }

    [Fact]
    public void Parse_ReportsAllRowErrors_AndKeepsNothing()
    {
        var result = ParseLines(Header, "Gut;;Weg;1;12345;Stadt;", ";;Weg;1;12345;Stadt;", "Klinikum;;Weg;1;;Stadt;");

        Assert.False(result.IsValid);
        Assert.Empty(result.Entries);
        Assert.Equal(new int?[] { 3, 4 }, result.Errors.Select(e => e.Line));
    }

    [Fact]
    public void Parse_MoreThanMaxEntries_IsRejected()
    {
        var rows = Enumerable.Range(0, AddressBookCsv.MaxEntries + 1).Select(i => $"Klinik {i};;Weg;1;12345;Stadt;");
        AssertSingleError(ParseLines([Header, .. rows]), AddressBookImportError.TooManyRows);
    }

    [Fact]
    public void Write_EmptyBook_IsTheTemplate()
    {
        var bytes = AddressBookCsv.Write([]);

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3));
        Assert.Equal(Header + "\r\n", Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
    }

    [Fact]
    public void Write_ThenParse_GivesTheSameEntries()
    {
        var original = ParseLines(Header,
            "\"Sportplatz \"\"Grüne Wiese\"\"\";;\"Am Sportpark; Eingang Nord\";3;12345;Musterstadt;",
            "Klinikum Süd – Kinderklinik;Krankenhaus;Musterstraße;1a;12345;Musterstadt;Deutschland").Entries;

        var reparsed = AddressBookCsv.Parse(AddressBookCsv.Write(original)).Entries;

        Assert.Equal(
            original.Select(e => (e.Name, e.Category, e.Street, e.HouseNumber, e.ZipCode, e.City, e.Country)),
            reparsed.Select(e => (e.Name, e.Category, e.Street, e.HouseNumber, e.ZipCode, e.City, e.Country)));
    }
}
