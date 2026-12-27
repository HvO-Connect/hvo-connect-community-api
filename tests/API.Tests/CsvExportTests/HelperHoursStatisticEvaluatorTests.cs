using System.Text;
using API.Controllers.CsvExport.Evaluator;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;
using API.Controllers.CsvExport.Writer;
using HVO.Domain;
using Xunit;
using static API.Tests.CsvExportTests.CsvExportFixtures;

namespace API.Tests.CsvExportTests;

public class HelperHoursStatisticEvaluatorTests
{
    private static readonly Guid GroupId = Guid.NewGuid();
    private const string UserA = "5c3b1a2e-2222-4a2b-9c3d-000000000001";

    private static string Entry(string? name, string? start, string? end, string? userId = null) =>
        System.Text.Json.JsonSerializer.Serialize(new { UserName = name, Start = start, End = end, UserId = userId });

    [Fact]
    public void Evaluate_SumsEntries_CountsDistinctHelpers_AndReportsSkippedEntries()
    {
        var bucket = CreateBucket("t1", "HvO", GroupId, "Gruppe A",
        [
            CreateProtocol("p1", "t1", 2, new DateTime(2026, 1, 1), GroupId.ToString()),
            CreateProtocol("p2", "t1", 2, new DateTime(2026, 1, 2), GroupId.ToString()),
            CreateProtocol("p3", "t1", 2, new DateTime(2026, 1, 3), GroupId.ToString()),
            CreateProtocol("p4", "t1", 1, new DateTime(2026, 1, 4), GroupId.ToString())
        ]);

        var field = CreateFieldDefinition("f1", "Helferstunden", "MultipleHelperHours", 2);
        var values = new[]
        {
            CreateFieldValue("p1", 2, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), true,
                Entry("Anna", "2026-01-01T10:00:00.000", "2026-01-01T12:30:00.000", UserA),
                Entry("max müller ", "2026-01-01T10:00:00.000", "2026-01-01T11:00:00.000"),
                // Empty row, not counted
                Entry(null, null, null)),
            CreateFieldValue("p2", 2, new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero), true,
                // Same user with a new name, and the same name written differently
                Entry("Anna Neu", "2026-01-02T08:00:00.000", "2026-01-02T09:00:00.000", UserA),
                Entry("Max Müller", "2026-01-02T08:00:00.000", "2026-01-02T08:30:00.000"),
                Entry("Ohne Ende", "2026-01-02T08:00:00.000", null),
                Entry("Rückwärts", "2026-01-02T09:00:00.000", "2026-01-02T08:00:00.000"),
                Entry("Unlesbar", "gestern", "heute")),
            CreateFieldValue("p3", 2, new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero), true, ""),
            CreateFieldValue("p4", 1, new DateTimeOffset(2026, 1, 4, 0, 0, 0, TimeSpan.Zero), false)
        };

        var result = HelperHoursStatisticEvaluator.Evaluate(field, values, CreateMetadata(bucket));

        Assert.Equal(150m + 60m + 60m + 30m, result.TotalMinutes);
        // Two entries without a user, already part of the total
        Assert.Equal(60m + 30m, result.UnregisteredMinutes);
        Assert.Equal(4, result.EntriesCounted);
        Assert.Equal(3, result.EntriesNotCounted);
        Assert.Equal(2, result.DistinctHelpers);

        Assert.Equal(3, result.ProtocolsWithField);
        Assert.Equal(1, result.ProtocolsWithoutField);
        Assert.Equal(2, result.ProtocolsWithEntries);
        Assert.Equal(1, result.ProtocolsWithoutEntries);

        var anna = result.PerHelper.Single(h => h.IsSystemUser);
        Assert.Equal("Anna Neu", anna.HelperName);
        Assert.Equal(2, anna.EntryCount);
        Assert.Equal(210m, anna.Minutes);

        var max = result.PerHelper.Single(h => !h.IsSystemUser);
        Assert.Equal(2, max.EntryCount);
        Assert.Equal(90m, max.Minutes);

        Assert.Equal(HelperHoursEntryStatus.Incomplete, result.Entries.Single(e => e.HelperName == "Ohne Ende").Status);
        Assert.Equal(HelperHoursEntryStatus.EndBeforeStart, result.Entries.Single(e => e.HelperName == "Rückwärts").Status);
        Assert.Equal(HelperHoursEntryStatus.InvalidTime, result.Entries.Single(e => e.HelperName == "Unlesbar").Status);
    }

    [Fact]
    public void Evaluate_LegacyUtcValues_AreReadAsLocalTime()
    {
        var bucket = CreateBucket("t1", "HvO", GroupId, "Gruppe A",
            [CreateProtocol("p1", "t1", 2, new DateTime(2026, 9, 14), GroupId.ToString())]);

        var field = CreateFieldDefinition("f1", "Helferstunden", "MultipleHelperHours", 2);
        var values = new[]
        {
            CreateFieldValue("p1", 2, new DateTimeOffset(2026, 9, 14, 0, 0, 0, TimeSpan.Zero), true,
                Entry("TEST", "2026-09-14T12:08:00.000Z", "2026-09-14T20:08:00.000Z"))
        };

        var result = HelperHoursStatisticEvaluator.Evaluate(field, values, CreateMetadata(bucket));

        Assert.Equal(480m, result.TotalMinutes);
        Assert.Equal(new DateTime(2026, 9, 14, 14, 8, 0), result.Entries.Single().Start);
    }

    [Fact]
    public void Evaluate_OtherFieldType_IsRejected()
    {
        var bucket = CreateBucket("t1", "HvO", GroupId, "Gruppe A",
            [CreateProtocol("p1", "t1", 2, new DateTime(2026, 1, 1), GroupId.ToString())]);

        var field = CreateFieldDefinition("f1", "Stunden", "Text", 2);

        Assert.Throws<ArgumentException>(() =>
            HelperHoursStatisticEvaluator.Evaluate(field, [], CreateMetadata(bucket)));
    }

    [Fact]
    public void Writer_WritesTotalsPerHelperAndEntries()
    {
        var bucket = CreateBucket("t1", "HvO", GroupId, "Gruppe A",
            [CreateProtocol("p1", "t1", 2, new DateTime(2026, 1, 1), GroupId.ToString())]);

        var field = CreateFieldDefinition("f1", "Helferstunden", "MultipleHelperHours", 2);
        var values = new[]
        {
            CreateFieldValue("p1", 2, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), true,
                Entry("Anna", "2026-01-01T10:00:00.000", "2026-01-01T12:30:00.000", UserA))
        };

        var result = HelperHoursStatisticEvaluator.Evaluate(field, values, CreateMetadata(bucket));
        var file = new HelperHoursStatisticWriter().Write(result);
        var csv = Encoding.Unicode.GetString(file.Content.AsSpan(Encoding.Unicode.GetPreamble().Length));

        Assert.Equal("Gruppe A_Helferstunden_Helferstunden.csv", file.FileName);
        Assert.Contains("Anzahl verschiedener Helfer;1", csv);
        Assert.Contains("Helferstunden gesamt (alle Helfer zusammen);2:30;150;\"2,5\"", csv);
        Assert.Contains("davon Helfer ohne Nutzerkonto im System (eingetragene Namen);0:00;0;0", csv);
        Assert.Contains("Anna;Nutzer im System;1;2:30;\"2,5\"", csv);
        Assert.Contains("01.01.2026 00:00;Anna;01.01.2026 10:00;01.01.2026 12:30;2:30;\"2,5\";Mitgezählt", csv);
    }

    // The total is at the top. A person in two groups counts once.
    [Fact]
    public void AllGroupsFile_StartsWithTotalsOverAllGroups()
    {
        var groupB = Guid.NewGuid();
        var bucketA = CreateBucket("t1", "HvO", GroupId, "Gruppe A",
            [CreateProtocol("p1", "t1", 2, new DateTime(2026, 1, 1), GroupId.ToString())]);
        var bucketB = CreateBucket("t1", "HvO", groupB, "Gruppe B",
            [CreateProtocol("p2", "t1", 2, new DateTime(2026, 1, 2), groupB.ToString())]);

        var field = CreateFieldDefinition("f1", "Helferstunden", "MultipleHelperHours", 2);
        var resultA = HelperHoursStatisticEvaluator.Evaluate(field,
        [
            CreateFieldValue("p1", 2, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), true,
                Entry("Anna", "2026-01-01T10:00:00.000", "2026-01-01T12:00:00.000", UserA),
                Entry("Gast", "2026-01-01T10:00:00.000", "2026-01-01T11:00:00.000"))
        ], CreateMetadata(bucketA));
        var resultB = HelperHoursStatisticEvaluator.Evaluate(field,
        [
            CreateFieldValue("p2", 2, new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero), true,
                Entry("Anna", "2026-01-02T10:00:00.000", "2026-01-02T13:00:00.000", UserA))
        ], CreateMetadata(bucketB));

        var writer = new HelperHoursStatisticWriter();
        var file = new AllGroupsCsvWriter().Write(
            [new AllGroupsCsvPart("Gruppe A", writer.Write(resultA)), new AllGroupsCsvPart("Gruppe B", writer.Write(resultB))],
            HelperHoursStatisticWriter.WriteAllGroupsSummary([resultA, resultB]));
        var csv = Encoding.Unicode.GetString(file.Content.AsSpan(Encoding.Unicode.GetPreamble().Length));

        var summaryStart = csv.IndexOf("Alle Gruppen zusammen", StringComparison.Ordinal);
        Assert.True(summaryStart >= 0 && summaryStart < csv.IndexOf("Gruppe: Gruppe A", StringComparison.Ordinal));
        Assert.Contains("Anzahl verschiedener Helfer;2", csv);
        Assert.Contains("Helferstunden gesamt (alle Helfer zusammen);6:00;360;6", csv);
        Assert.Contains("davon Helfer ohne Nutzerkonto im System (eingetragene Namen);1:00;60;1", csv);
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
            NotApprovedCount = 0,
            InApprovalCount = 0,
            ApprovedCount = 0
        };
}
