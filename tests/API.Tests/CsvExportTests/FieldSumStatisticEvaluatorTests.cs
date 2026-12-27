using System.Text;
using API.Controllers.CsvExport.Evaluator;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;
using API.Controllers.CsvExport.Writer;
using HVO.Domain;
using Xunit;
using static API.Tests.CsvExportTests.CsvExportFixtures;

namespace API.Tests.CsvExportTests;

// Reading and adding values, and the resulting CSV
public class FieldSumStatisticEvaluatorTests
{
    private static readonly Guid GroupId = Guid.NewGuid();

    [Theory]
    [InlineData("7", 7)]
    [InlineData("7,5", 7.5)]
    [InlineData("7.5", 7.5)]
    [InlineData("  12  ", 12)]
    [InlineData("3,25", 3.25)]
    [InlineData("0", 0)]
    public void TryParseNumber_AcceptsUnambiguousNumbers(string raw, double expected)
    {
        Assert.True(FieldSumStatisticEvaluator.TryParseNumber(raw, out var number));
        Assert.Equal((decimal)expected, number);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("5 h")]
    [InlineData("5h")]
    [InlineData("1.234,5")]
    [InlineData("1.234.567")]
    [InlineData("7,")]
    [InlineData(",5")]
    [InlineData("1e3")]
    [InlineData("-3")]
    [InlineData("-0")]
    [InlineData("+3,25")]
    [InlineData("٣")]
    [InlineData("99999999999999999999999999999999")]
    public void TryParseNumber_RejectsAmbiguousOrNonNumericValues(string raw)
    {
        Assert.False(FieldSumStatisticEvaluator.TryParseNumber(raw, out _));
    }

    [Fact]
    public void Evaluate_SumsNumbersAndReportsSkippedProtocols()
    {
        var bucket = CreateBucket("t1", "Sanitätsdienst", GroupId, "Gruppe A",
        [
            CreateNamedProtocol("p1", new DateTime(2026, 1, 3), "Einsatz 1"),
            CreateNamedProtocol("p2", new DateTime(2026, 1, 1), "Einsatz 2"),
            CreateNamedProtocol("p3", new DateTime(2026, 1, 2), "Einsatz 3"),
            CreateNamedProtocol("p4", new DateTime(2026, 1, 4), "Einsatz 4"),
            CreateNamedProtocol("p5", new DateTime(2026, 1, 5), "Einsatz 5", templateVersion: 1)
        ]);

        var field = CreateFieldDefinition("f1", "Helferstunden", "Text", 2);
        var values = new[]
        {
            CreateFieldValue("p1", 2, new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero), true, "12,5"),
            CreateFieldValue("p2", 2, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), true, "4"),
            CreateFieldValue("p3", 2, new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero), true, "ca. 3 Stunden"),
            CreateFieldValue("p4", 2, new DateTimeOffset(2026, 1, 4, 0, 0, 0, TimeSpan.Zero), true, " "),
            CreateFieldValue("p5", 1, new DateTimeOffset(2026, 1, 5, 0, 0, 0, TimeSpan.Zero), false)
        };

        var result = FieldSumStatisticEvaluator.Evaluate(field, values, CreateMetadata(bucket));

        Assert.Equal(16.5m, result.Statistics.Sum);
        Assert.Equal(2, result.Statistics.ValidValueCount);
        Assert.Equal(4, result.ProtocolsWithField);
        Assert.Equal(1, result.ProtocolsWithoutField);
        Assert.Equal(2, result.ProtocolsWithNumber);
        Assert.Equal(1, result.ProtocolsWithoutValue);
        Assert.Equal(1, result.ProtocolsWithInvalidValue);

        Assert.Equal(["p2", "p3", "p1", "p4", "p5"], result.Entries.Select(e => e.ProtocolId));

        var invalid = result.Entries.Single(e => e.ProtocolId == "p3");
        Assert.Equal(FieldSumEntryStatus.NotANumber, invalid.Status);
        Assert.Equal("ca. 3 Stunden", invalid.RawValue);
        Assert.Null(invalid.NumericValue);

        Assert.Equal(FieldSumEntryStatus.Empty, result.Entries.Single(e => e.ProtocolId == "p4").Status);
        Assert.Equal(FieldSumEntryStatus.FieldMissing, result.Entries.Single(e => e.ProtocolId == "p5").Status);
    }

    [Fact]
    public void Evaluate_MultipleStoredEntriesInField_AreNotReadable()
    {
        var bucket = CreateBucket("t1", "Vorlage", GroupId, "Gruppe A",
        [
            CreateNamedProtocol("p1", new DateTime(2026, 1, 1), "A"),
            CreateNamedProtocol("p2", new DateTime(2026, 1, 2), "B")
        ]);

        var field = CreateFieldDefinition("f1", "Stunden", "SmallText", 2);
        var values = new[]
        {
            CreateFieldValue("p1", 2, DateTimeOffset.UnixEpoch, true, "2", "3,5"),
            CreateFieldValue("p2", 2, DateTimeOffset.UnixEpoch, true, "4", "")
        };

        var result = FieldSumStatisticEvaluator.Evaluate(field, values, CreateMetadata(bucket));

        // Empty extra entries are ignored.
        Assert.Equal(4m, result.Statistics.Sum);
        Assert.Equal(FieldSumEntryStatus.NotANumber, result.Entries.Single(e => e.ProtocolId == "p1").Status);
        Assert.Equal("2 | 3,5", result.Entries.Single(e => e.ProtocolId == "p1").RawValue);
    }

    [Fact]
    public void Evaluate_NegativeNumber_IsNotCounted()
    {
        var bucket = CreateBucket("t1", "Vorlage", GroupId, "Gruppe A",
        [
            CreateNamedProtocol("p1", new DateTime(2026, 1, 1), "A"),
            CreateNamedProtocol("p2", new DateTime(2026, 1, 2), "B")
        ]);

        var field = CreateFieldDefinition("f1", "Stunden", "Text", 2);
        var values = new[]
        {
            CreateFieldValue("p1", 2, DateTimeOffset.UnixEpoch, true, "5"),
            CreateFieldValue("p2", 2, DateTimeOffset.UnixEpoch, true, "-3")
        };

        var result = FieldSumStatisticEvaluator.Evaluate(field, values, CreateMetadata(bucket));

        Assert.Equal(5m, result.Statistics.Sum);
        Assert.Equal(1, result.ProtocolsWithInvalidValue);
        Assert.Equal(FieldSumEntryStatus.NotANumber, result.Entries.Single(e => e.ProtocolId == "p2").Status);
    }

    [Fact]
    public void Evaluate_NoNumbers_LeavesSumEmpty()
    {
        var bucket = CreateBucket("t1", "Vorlage", GroupId, "Gruppe A",
            [CreateNamedProtocol("p1", new DateTime(2026, 1, 1), "A")]);

        var field = CreateFieldDefinition("f1", "Stunden", "Text", 2);
        var values = new[] { CreateFieldValue("p1", 2, DateTimeOffset.UnixEpoch, true, "") };

        var result = FieldSumStatisticEvaluator.Evaluate(field, values, CreateMetadata(bucket));

        Assert.Null(result.Statistics.Sum);
        Assert.Equal(0, result.Statistics.ValidValueCount);
    }

    [Theory]
    [InlineData("Date")]
    [InlineData("Singleselect")]
    [InlineData("MultipleHelperHours")]
    public void Evaluate_RejectsNonTextFields(string fieldType)
    {
        var bucket = CreateBucket("t1", "Vorlage", GroupId, "Gruppe A",
            [CreateNamedProtocol("p1", new DateTime(2026, 1, 1), "A")]);

        var field = CreateFieldDefinition("f1", "Feld", fieldType, 2);

        Assert.Throws<ArgumentException>(() =>
            FieldSumStatisticEvaluator.Evaluate(field, [], CreateMetadata(bucket)));
    }

    [Fact]
    public void Writer_ListsSumAndMarksInvalidValues()
    {
        var bucket = CreateBucket("t1", "Vorlage", GroupId, "Gruppe A",
        [
            CreateNamedProtocol("p1", new DateTime(2026, 1, 1), "A"),
            CreateNamedProtocol("p2", new DateTime(2026, 1, 2), "B")
        ]);

        var field = CreateFieldDefinition("f1", "Helferstunden", "Text", 2);
        var values = new[]
        {
            CreateFieldValue("p1", 2, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), true, "7.25"),
            CreateFieldValue("p2", 2, new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero), true, "=SUM(A1)")
        };

        var result = FieldSumStatisticEvaluator.Evaluate(field, values, CreateMetadata(bucket));
        var file = new FieldSumStatisticWriter().Write(result);
        var csv = Encoding.Unicode.GetString(file.Content.AsSpan(Encoding.Unicode.GetPreamble().Length));

        Assert.Equal("Gruppe A_Summe_Helferstunden.csv", file.FileName);
        Assert.Contains("Summe (alle Protokolle zusammen);\"7,25\"", csv);
        Assert.Contains("01.01.2026 00:00;7.25;\"7,25\";Mitgezählt", csv);
        Assert.Contains("02.01.2026 00:00;'=SUM(A1);;Kein Zahlenwert - nicht mitgezählt", csv);
    }

    private static ResolvedProtocol CreateNamedProtocol(
        string protocolId,
        DateTime date,
        string name,
        int templateVersion = 2)
    {
        var protocol = CreateProtocol(protocolId, "t1", templateVersion, date, GroupId.ToString());
        protocol.Protocol.ProtocolModel.NameFieldOfProtocol = [name];
        return protocol;
    }

    private static StatisticResultMetadata CreateMetadata(
        ProtocolGroupBucket bucket) =>
        new()
        {
            TemplateId = bucket.TemplateId,
            TemplateName = bucket.TemplateName,
            GroupId = bucket.GroupId,
            GroupName = bucket.GroupName,
            StartTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            EndTime = new DateTimeOffset(2026, 1, 31, 23, 59, 59, TimeSpan.Zero),
            TotalProtocols = bucket.Protocols.Count,
            NotApprovedCount = bucket.Protocols.Count(p => p.Protocol.ProtocolModel.State == ProtocolState.NotApproved),
            InApprovalCount = 0,
            ApprovedCount = 0
        };
}
