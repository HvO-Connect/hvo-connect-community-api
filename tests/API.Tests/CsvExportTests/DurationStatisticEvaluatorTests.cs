using System.Text;
using API.Controllers.CsvExport.Evaluator;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;
using API.Controllers.CsvExport.Writer;
using HVO.Domain;
using Xunit;
using static API.Tests.CsvExportTests.CsvExportFixtures;

namespace API.Tests.CsvExportTests;

public class DurationStatisticEvaluatorTests
{
    private static readonly Guid GroupId = Guid.NewGuid();
    private static readonly DateTimeOffset ProtocolDate = new(2026, 10, 11, 8, 0, 0, TimeSpan.Zero);

    private static readonly ResolvedFieldDefinition StatusField = CreateFieldDefinition("status", "Statuszeiten", "StatusTimes", 2);
    private static readonly ResolvedFieldDefinition AlarmField = CreateFieldDefinition("alarm", "Alarm", "AlarmAutofill", 2);
    private static readonly ResolvedFieldDefinition BeginDateField = CreateFieldDefinition("d1", "Datum Beginn", "Date", 2);
    private static readonly ResolvedFieldDefinition BeginTimeField = CreateFieldDefinition("t1", "Uhrzeit Beginn", "Time", 2);
    private static readonly ResolvedFieldDefinition EndDateField = CreateFieldDefinition("d2", "Datum Ende", "Date", 2);
    private static readonly ResolvedFieldDefinition EndTimeField = CreateFieldDefinition("t2", "Uhrzeit Ende", "Time", 2);
    private static readonly ResolvedFieldDefinition BeginDateTimeField = CreateFieldDefinition("dt1", "Beginn", "DateTime", 2);
    private static readonly ResolvedFieldDefinition EndDateTimeField = CreateFieldDefinition("dt2", "Ende", "Timestamp", 2);

    [Fact]
    public void StatusField_SameDateSource_EndBeforeBegin_IsNextDay()
    {
        var begin = Point(StatusField, "Status3", StatusField);
        var end = Point(StatusField, "Einsatzende", StatusField);

        var result = Evaluate(begin, end, new()
        {
            ["status"] =
            [
                Value("p1", Status(("Datum", "2026-10-10"), ("Status3", "23:55"), ("Einsatzende", "02:10"))),
                Value("p2", Status(("Datum", "2026-10-10"), ("Status3", "14:00"), ("Einsatzende", "15:30")))
            ]
        });

        var overnight = result.Entries.Single(e => e.ProtocolId == "p1");
        Assert.Equal(DurationEntryStatus.Counted, overnight.Status);
        Assert.True(overnight.EndMovedToNextDay);
        Assert.Equal(135m, overnight.Minutes);
        Assert.Equal(new DateTime(2026, 10, 10, 23, 55, 0), overnight.Begin);
        Assert.Equal(new DateTime(2026, 10, 11, 2, 10, 0), overnight.End);

        var sameDay = result.Entries.Single(e => e.ProtocolId == "p2");
        Assert.False(sameDay.EndMovedToNextDay);
        Assert.Equal(90m, sameDay.Minutes);

        Assert.True(result.SameDateSource);
        Assert.Equal(2, result.ProtocolsCounted);
        Assert.Equal(1, result.ProtocolsWithEndOnNextDay);
        Assert.Equal(225m, result.Statistics.Sum);
        Assert.Equal(112.5m, result.Statistics.Median);
    }

    [Fact]
    public void DifferentDateSources_OvernightDates_AreTakenAsEntered()
    {
        var begin = Point(BeginTimeField, null, BeginDateField);
        var end = Point(EndTimeField, null, EndDateField);

        var result = Evaluate(begin, end, new()
        {
            ["t1"] = [Value("p1", "23:55:00.000")],
            ["d1"] = [Value("p1", "2026-10-10")],
            ["t2"] = [Value("p1", "02:10:00.000")],
            ["d2"] = [Value("p1", "2026-10-11")]
        });

        var entry = Assert.Single(result.Entries);
        Assert.False(result.SameDateSource);
        Assert.Equal(DurationEntryStatus.Counted, entry.Status);
        Assert.False(entry.EndMovedToNextDay);
        Assert.Equal(135m, entry.Minutes);
    }

    [Fact]
    public void DifferentDateSources_EndBeforeBegin_IsNotCounted()
    {
        var begin = Point(BeginTimeField, null, BeginDateField);
        var end = Point(EndTimeField, null, EndDateField);

        var result = Evaluate(begin, end, new()
        {
            ["t1"] = [Value("p1", "23:55")],
            ["d1"] = [Value("p1", "2026-10-10")],
            ["t2"] = [Value("p1", "02:10")],
            ["d2"] = [Value("p1", "2026-10-10")]
        });

        var entry = Assert.Single(result.Entries);
        Assert.Equal(DurationEntryStatus.EndBeforeBegin, entry.Status);
        Assert.Null(entry.Minutes);
        Assert.Equal(1, result.ProtocolsWithEndBeforeBegin);
        Assert.Equal(0, result.ProtocolsCounted);
        Assert.Null(result.Statistics.Sum);
    }

    [Fact]
    public void AlarmTimeToStatus_WithAlarmDateForBoth_RollsOverMidnight()
    {
        // The status has no date, so the date of the alarm is used.
        var begin = Point(AlarmField, null, AlarmField);
        var end = Point(StatusField, "Status4", AlarmField);

        var result = Evaluate(begin, end, new()
        {
            ["alarm"] = [Value("p1", ValueClassJson("Alarmzeit", "2026-10-10T23:50:00.000"), ValueClassJson("Meldetext", "RD 1"))],
            ["status"] = [Value("p1", Status(("Status4", "00:10")))]
        });

        var entry = Assert.Single(result.Entries);
        Assert.Equal(DurationEntryStatus.Counted, entry.Status);
        Assert.True(entry.EndMovedToNextDay);
        Assert.Equal(20m, entry.Minutes);
    }

    [Fact]
    public void LegacyUtcValues_AreReadAsLocalTime()
    {
        // Old value: 21:30 UTC is 23:30 in Berlin.
        var begin = Point(BeginDateTimeField, null, BeginDateTimeField);
        var end = Point(EndDateTimeField, null, EndDateTimeField);

        var result = Evaluate(begin, end, new()
        {
            ["dt1"] = [Value("p1", "2026-07-01T21:30:00.000Z")],
            ["dt2"] = [Value("p1", "2026-07-02T00:15:00.000")]
        });

        var entry = Assert.Single(result.Entries);
        Assert.Equal(new DateTime(2026, 7, 1, 23, 30, 0), entry.Begin);
        Assert.Equal(45m, entry.Minutes);
    }

    [Fact]
    public void Duration_AcrossDaylightSavingChange_IsRealElapsedTime()
    {
        // The clocks change in this night, so it is 3.5 hours.
        var begin = Point(BeginDateTimeField, null, BeginDateTimeField);
        var end = Point(EndDateTimeField, null, EndDateTimeField);

        var result = Evaluate(begin, end, new()
        {
            ["dt1"] = [Value("p1", "2026-10-25T01:30:00.000")],
            ["dt2"] = [Value("p1", "2026-10-25T04:00:00.000")]
        });

        Assert.Equal(210m, Assert.Single(result.Entries).Minutes);
    }

    [Fact]
    public void MissingAndInvalidValues_AreListedPerPart()
    {
        var begin = Point(StatusField, "Status3", StatusField);
        var end = Point(StatusField, "Status4", StatusField);

        var result = Evaluate(begin, end, new()
        {
            ["status"] =
            [
                Value("p1", Status(("Datum", "2026-10-10"), ("Status3", "10:00"), ("Status4", ""))),
                Value("p2", Status(("Status3", "10:00"), ("Status4", "10:20"))),
                Value("p3", Status(("Datum", "2026-10-10"), ("Status3", "kaputt"), ("Status4", "10:20"))),
                Value("p4", fieldExists: false)
            ]
        });

        var missingEnd = result.Entries.Single(e => e.ProtocolId == "p1");
        Assert.Equal(DurationEntryStatus.ValueMissing, missingEnd.Status);
        Assert.Equal([new DurationIssue(DurationPart.EndTime, DurationEntryStatus.ValueMissing)], missingEnd.Issues);

        // The date of the protocol is not used instead.
        var missingDate = result.Entries.Single(e => e.ProtocolId == "p2");
        Assert.Equal(DurationEntryStatus.ValueMissing, missingDate.Status);
        Assert.Equal(
            [DurationPart.BeginDate, DurationPart.EndDate],
            missingDate.Issues.Select(issue => issue.Part));

        var invalid = result.Entries.Single(e => e.ProtocolId == "p3");
        Assert.Equal(DurationEntryStatus.InvalidValue, invalid.Status);

        Assert.Equal(DurationEntryStatus.FieldMissing, result.Entries.Single(e => e.ProtocolId == "p4").Status);

        Assert.Equal(0, result.ProtocolsCounted);
        Assert.Equal(2, result.ProtocolsWithMissingValue);
        Assert.Equal(1, result.ProtocolsWithInvalidValue);
        Assert.Equal(1, result.ProtocolsWithoutField);
    }

    [Fact]
    public void TimeField_DateOnlyValueInDateTimeField_IsInvalidTime()
    {
        var begin = Point(BeginDateTimeField, null, BeginDateTimeField);
        var end = Point(EndDateTimeField, null, EndDateTimeField);

        var result = Evaluate(begin, end, new()
        {
            ["dt1"] = [Value("p1", "2026-10-10")],
            ["dt2"] = [Value("p1", "2026-10-10T12:00:00.000")]
        });

        var entry = Assert.Single(result.Entries);
        Assert.Equal(DurationEntryStatus.InvalidValue, entry.Status);
        Assert.Equal([new DurationIssue(DurationPart.BeginTime, DurationEntryStatus.InvalidValue)], entry.Issues);
    }

    [Theory]
    [InlineData("StatusTimes", null, "StatusTimes")]       // Missing status
    [InlineData("StatusTimes", "Datum", "StatusTimes")]    // "Datum" is not a time
    [InlineData("Time", "Status3", "Date")]                // Only StatusTimes has a status
    [InlineData("Date", null, "Date")]                     // No time
    [InlineData("Time", null, "Time")]                     // No date
    [InlineData("Text", null, "Date")]
    public void CreatePoint_RejectsInvalidSelection(string timeType, string? status, string dateType)
    {
        Assert.Throws<ArgumentException>(() => DurationStatisticEvaluator.CreatePoint(
            CreateFieldDefinition("a", "A", timeType, 2),
            status,
            CreateFieldDefinition("b", "B", dateType, 2),
            "Beginn"));
    }

    [Fact]
    public void CreatePoint_ErrorShownToUser_HasNoParameterSuffix()
    {
        var exception = Assert.Throws<ArgumentException>(() => DurationStatisticEvaluator.CreatePoint(
            CreateFieldDefinition("a", "A", "Time", 2),
            "Status3",
            CreateFieldDefinition("b", "B", "Date", 2),
            "Beginn"));

        Assert.Equal(
            "Beginn: Ein Status kann nur beim Statusfeld gewählt werden.",
            API.Controllers.CsvStatisticController.UserMessage(exception));
    }

    [Theory]
    [InlineData("Time", null, "Date")]
    [InlineData("DateTime", null, "DateTime")]
    [InlineData("Timestamp", null, "StatusTimes")]
    [InlineData("AlarmAutofill", null, "AlarmAutofill")]
    [InlineData("StatusTimes", "Einsatzende", "Date")]
    public void CreatePoint_AcceptsValidSelection(string timeType, string? status, string dateType)
    {
        var point = DurationStatisticEvaluator.CreatePoint(
            CreateFieldDefinition("a", "A", timeType, 2),
            status,
            CreateFieldDefinition("b", "B", dateType, 2),
            "Beginn");

        Assert.Equal(status, point.TimeStatus);
    }

    [Fact]
    public void Writer_ListsDurationsAndNotes()
    {
        var begin = Point(StatusField, "Status3", StatusField);
        var end = Point(StatusField, "Einsatzende", StatusField);

        var result = Evaluate(begin, end, new()
        {
            ["status"] =
            [
                Value("p1", Status(("Datum", "2026-10-10"), ("Status3", "23:55"), ("Einsatzende", "02:10"))),
                Value("p2", Status(("Datum", "2026-10-10"), ("Status3", "10:00")))
            ]
        });

        var file = new DurationStatisticWriter().Write(result);
        var csv = Encoding.Unicode.GetString(file.Content.AsSpan(Encoding.Unicode.GetPreamble().Length));

        Assert.Equal("Gruppe A_Zeitspanne_Statuszeiten (Status 3)_bis_Statuszeiten (Einsatzende).csv", file.FileName);
        Assert.Contains("Uhrzeit Beginn aus;Statuszeiten (Status 3)", csv);
        Assert.Contains("Datum Ende aus;Statuszeiten (Datum)", csv);
        Assert.Contains("Summe (alle Protokolle zusammen);2:15;135;\"2,25\"", csv);
        Assert.Contains("10.10.2026 23:55;11.10.2026 02:10;2:15;135;Mitgezählt - Ende am Folgetag", csv);
        Assert.Contains("10.10.2026 10:00;;;;Uhrzeit Ende fehlt - nicht mitgezählt", csv);
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(59.6, "1:00")]
    [InlineData(135, "2:15")]
    [InlineData(7505, "125:05")]
    public void FormatHoursMinutes_DoesNotWrapAt24Hours(double minutes, string expected)
    {
        Assert.Equal(expected, DurationStatisticWriter.FormatHoursMinutes((decimal)minutes));
    }

    private static DurationPointDefinition Point(
        ResolvedFieldDefinition timeField,
        string? status,
        ResolvedFieldDefinition dateField) =>
        DurationStatisticEvaluator.CreatePoint(timeField, status, dateField, "Test");

    private static DurationStatisticResult Evaluate(
        DurationPointDefinition begin,
        DurationPointDefinition end,
        Dictionary<string, IReadOnlyList<ResolvedFieldValue>> valuesByField)
    {
        var protocolIds = valuesByField.Values.First().Select(value => value.ProtocolId).ToList();
        var bucket = CreateBucket("t1", "Vorlage", GroupId, "Gruppe A",
            protocolIds.Select(id => CreateProtocol(id, "t1", 2, ProtocolDate.DateTime, GroupId.ToString())).ToList());

        return DurationStatisticEvaluator.Evaluate(begin, end, valuesByField, CreateMetadata(bucket));
    }

    private static ResolvedFieldValue Value(string protocolId, params string?[] values) =>
        CreateFieldValue(protocolId, 2, ProtocolDate, true, values);

    private static ResolvedFieldValue Value(string protocolId, bool fieldExists) =>
        CreateFieldValue(protocolId, 1, ProtocolDate, fieldExists);

    private static string[] Status(params (string Type, string Value)[] entries) =>
        entries.Select(entry => ValueClassJson(entry.Type, entry.Value)).ToArray();

    private static StatisticResultMetadata CreateMetadata(
        ProtocolGroupBucket bucket) =>
        new()
        {
            TemplateId = bucket.TemplateId,
            TemplateName = bucket.TemplateName,
            GroupId = bucket.GroupId,
            GroupName = bucket.GroupName,
            StartTime = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero),
            EndTime = new DateTimeOffset(2026, 10, 31, 23, 59, 59, TimeSpan.Zero),
            TotalProtocols = bucket.Protocols.Count,
            NotApprovedCount = bucket.Protocols.Count(p => p.Protocol.ProtocolModel.State == ProtocolState.NotApproved),
            InApprovalCount = 0,
            ApprovedCount = 0
        };
}
