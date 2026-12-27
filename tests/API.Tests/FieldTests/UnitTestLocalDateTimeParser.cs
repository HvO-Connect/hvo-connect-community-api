using System.Text.Json;
using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Normalizer;
using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestLocalDateTimeParser
{
    [Theory]
    [InlineData("2026-02-07T14:32:00.000")]          // Most fields of the app
    [InlineData("2026-02-07T14:32:00.123456")]       // Timestamp field of the app
    [InlineData("2026-02-07T14:32")]
    [InlineData("2026-02-07 14:32:00")]
    [InlineData("2026-02-07T14:32:00+04:00")]        // The offset is ignored
    [InlineData("2026-02-07T13:32:00.000Z")]         // Old value in UTC, winter
    [InlineData("07.02.2026 14:32")]                 // Old value from Divera
    [InlineData(" 7.2.2026 14:32 ")]
    public void TryParseDateTime_ReadsLocalWallClock(string value)
    {
        Assert.True(LocalDateTimeParser.TryParseDateTime(value, out var result));

        Assert.Equal(new DateTime(2026, 2, 7, 14, 32, 0), result.AddTicks(-(result.Ticks % TimeSpan.TicksPerMinute)));
        Assert.Equal(DateTimeKind.Unspecified, result.Kind);
    }

    [Fact]
    public void TryParseDateTime_ConvertsLegacyUtcToBerlin_InSummerTime()
    {
        Assert.True(LocalDateTimeParser.TryParseDateTime("2026-07-07T12:32:00Z", out var result));

        Assert.Equal(new DateTime(2026, 7, 7, 14, 32, 0), result);
    }

    [Fact]
    public void TryParseDateTime_LegacyUtcCanShiftTheDate()
    {
        // 23:30 UTC on February 6 is 00:30 on February 7 in Berlin.
        Assert.True(LocalDateTimeParser.TryParseDateTime("2026-02-06T23:30:00.000Z", out var result));

        Assert.Equal(new DateTime(2026, 2, 7, 0, 30, 0), result);
    }

    [Fact]
    public void TryParseDateTime_DiveraFormat_DayAboveTwelve_IsNotSwapped()
    {
        Assert.True(LocalDateTimeParser.TryParseDateTime("15.02.2026 14:32", out var result));

        Assert.Equal(new DateTime(2026, 2, 15, 14, 32, 0), result);
    }

    [Theory]
    [InlineData("2026-02-07")]
    [InlineData("14:32")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("not-a-date")]
    [InlineData("2026-02-30T10:00:00")]
    [InlineData("2026-02-07T25:00:00")]
    public void TryParseDateTime_ReturnsFalse_WithoutDateAndTime(string? value)
    {
        Assert.False(LocalDateTimeParser.TryParseDateTime(value, out _));
    }

    [Theory]
    [InlineData("2026-02-07")]
    [InlineData("2026-02-07T14:32:00.000")]
    [InlineData("2026-02-06T23:30:00.000Z")]
    [InlineData("07.02.2026")]
    [InlineData("7.2.2026 14:32")]
    public void TryParseDate_ReadsDatePart(string value)
    {
        Assert.True(LocalDateTimeParser.TryParseDate(value, out var result));

        Assert.Equal(new DateOnly(2026, 2, 7), result);
    }

    [Fact]
    public void TryParseDate_ReturnsFalse_ForTimeOnly()
    {
        Assert.False(LocalDateTimeParser.TryParseDate("14:32", out _));
    }

    [Theory]
    [InlineData("14:32", 14, 32)]
    [InlineData("14:32:00.000", 14, 32)]             // Time field of the app
    [InlineData("9:05", 9, 5)]
    [InlineData("00:00", 0, 0)]
    [InlineData("00:00:00.000", 0, 0)]
    [InlineData("2026-02-07T14:32:00.000", 14, 32)]
    [InlineData("2026-02-07T13:32:00.000Z", 14, 32)]
    public void TryParseTime_ReadsTimePart(string value, int hour, int minute)
    {
        Assert.True(LocalDateTimeParser.TryParseTime(value, out var result));

        Assert.Equal(new TimeOnly(hour, minute), new TimeOnly(result.Hour, result.Minute));
    }

    [Theory]
    [InlineData("2026-02-07")]
    [InlineData("24:00")]
    [InlineData("12:60")]
    public void TryParseTime_ReturnsFalse_WithoutValidTime(string value)
    {
        Assert.False(LocalDateTimeParser.TryParseTime(value, out _));
    }

    [Theory]
    [InlineData("2026-02-07T14:32:00.000")]
    [InlineData("15.02.2026 14:32")]
    [InlineData("00:00:00.000")]
    [InlineData("2026-02-07")]
    [InlineData("Feb 7, 2026")]                      // Was also accepted before
    public void IsAcceptedValue_AcceptsKnownFormats(string value)
    {
        Assert.True(LocalDateTimeParser.IsAcceptedValue(value));
    }

    [Theory]
    [InlineData("not-a-date")]
    [InlineData("")]
    [InlineData(null)]
    public void IsAcceptedValue_RejectsUnreadableValues(string? value)
    {
        Assert.False(LocalDateTimeParser.IsAcceptedValue(value));
    }

    [Fact]
    public void IsAcceptedValue_RequireTime_RejectsDateOnly()
    {
        Assert.False(LocalDateTimeParser.IsAcceptedValue("2026-02-07", requireTime: true));
        Assert.True(LocalDateTimeParser.IsAcceptedValue("00:00", requireTime: true));
    }

    [Fact]
    public void Display_FormatsGerman_AndFallsBackToRawValue()
    {
        Assert.Equal("07.02.2026 14:32", LocalDateTimeParser.DisplayDateTime("2026-02-07T13:32:00.000Z"));
        Assert.Equal("07.02.2026 14:32", LocalDateTimeParser.DisplayDateTime("07.02.2026 14:32"));
        Assert.Equal("07.02.2026", LocalDateTimeParser.DisplayDateTime("2026-02-07"));
        Assert.Equal("07.02.2026", LocalDateTimeParser.DisplayDate("2026-02-07"));
        Assert.Equal("00:00", LocalDateTimeParser.DisplayTime("00:00:00.000"));
        Assert.Equal("unbekannt", LocalDateTimeParser.DisplayDateTime(" unbekannt "));
        Assert.Equal(string.Empty, LocalDateTimeParser.DisplayTime(null));
    }

    [Fact]
    public void ToDayRange_CoversWholeDays()
    {
        var (from, toExclusive) = LocalDateTimeParser.ToDayRange(
            new DateTime(2026, 2, 1, 0, 0, 0),
            new DateTime(2026, 2, 7, 0, 0, 0));

        Assert.Equal(new DateTime(2026, 2, 1), from);
        Assert.Equal(new DateTime(2026, 2, 8), toExclusive);
    }

    [Fact]
    public void ToDayRange_LegacyUtcValue_UsesBerlinDay()
    {
        // Old app: midnight in Berlin, sent as UTC
        var (from, _) = LocalDateTimeParser.ToDayRange(
            new DateTime(2026, 1, 31, 23, 0, 0, DateTimeKind.Utc), null);

        Assert.Equal(new DateTime(2026, 2, 1), from);
    }

    [Fact]
    public void InstantToLocal_ConvertsServerUtcToBerlin()
    {
        Assert.Equal(new DateTime(2026, 2, 7, 14, 32, 0),
            LocalDateTimeParser.InstantToLocal(new DateTime(2026, 2, 7, 13, 32, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 7, 7, 14, 32, 0),
            LocalDateTimeParser.InstantToLocal(new DateTime(2026, 7, 7, 12, 32, 0, DateTimeKind.Unspecified)));
    }

    // Durations when the clocks change in Berlin

    [Theory]
    [InlineData("2026-02-07T01:30:00", "2026-02-07T04:00:00", 2.5)]   // Normal day
    [InlineData("2026-03-29T01:30:00", "2026-03-29T04:00:00", 1.5)]   // Clocks go forward
    [InlineData("2026-10-25T01:30:00", "2026-10-25T04:00:00", 3.5)]   // Clocks go back
    [InlineData("2026-03-28T22:00:00", "2026-03-29T06:00:00", 7.0)]   // Night shift while the clocks change
    public void Duration_UsesRealElapsedTime(string start, string end, double expectedHours)
    {
        LocalDateTimeParser.TryParseDateTime(start, out var s);
        LocalDateTimeParser.TryParseDateTime(end, out var e);

        Assert.Equal(expectedHours, LocalDateTimeParser.Duration(s, e).TotalHours, precision: 6);
    }

    [Fact]
    public void Duration_TimeInSpringGap_IsReadAsStandardTime()
    {
        // 02:30 does not exist on this day. As winter time, it is 03:30 in summer time.
        var duration = LocalDateTimeParser.Duration(
            new DateTime(2026, 3, 29, 2, 30, 0), new DateTime(2026, 3, 29, 4, 0, 0));

        Assert.Equal(0.5, duration.TotalHours, precision: 6);
    }

    [Theory]
    [InlineData("2026-02-07", 300)]   // Normal day: 3 hours
    [InlineData("2026-03-29", 200)]   // March: 2 hours
    [InlineData("2026-10-25", 400)]   // October: 4 hours
    public void VolumeFromRate_UsesRealDurationAcrossDstChange(string day, decimal expectedMl)
    {
        // 100 ml/h from 01:00 to 04:00
        var entry = JsonSerializer.Serialize(new
        {
            EntryType = "Infusion",
            Rate = 100m,
            RateUnit = "ml/h",
            Start = $"{day}T01:00:00.000",
            Stop = $"{day}T04:00:00.000"
        });
        var values = new List<ResolvedFieldValue>
        {
            new()
            {
                ProtocolId = "p1",
                TemplateVersion = 0,
                ProtocolDate = DateTimeOffset.UnixEpoch,
                FieldExists = true,
                Values = new List<string?> { entry }
            }
        };

        var result = new VolumeInFieldValueNormalizer().Normalize(values);

        Assert.Equal(expectedMl, Assert.Single(result.Values));
    }

    // Must not change the time zone, because other tests run at the same time.
    [Fact]
    public void ConfigureTimeZone_RejectsUnknownZone_AndDefaultsToBerlin()
    {
        Assert.Throws<InvalidOperationException>(() => LocalDateTimeParser.ConfigureTimeZone("Mars/Olympus"));

        LocalDateTimeParser.ConfigureTimeZone(null);
        Assert.Equal(new DateTime(2026, 2, 7, 14, 32, 0),
            LocalDateTimeParser.InstantToLocal(new DateTime(2026, 2, 7, 13, 32, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void VolumeEntry_ReadsLocalAndLegacyUtcTimes()
    {
        var entry = JsonSerializer.Deserialize<VolumeEntry>(
            """{"Time":"2026-02-07T14:32:00.000","Start":"2026-02-07T13:00:00.000Z","Stop":null}""");

        Assert.NotNull(entry);
        Assert.Equal(new DateTime(2026, 2, 7, 14, 32, 0), entry.Time);
        Assert.Equal(new DateTime(2026, 2, 7, 14, 0, 0), entry.Start);
        Assert.Null(entry.Stop);
    }

    [Fact]
    public void MeasurementTimeSeriesEntry_RoundTripsWithoutZone()
    {
        var json = JsonSerializer.Serialize(new MeasurementTimeSeriesEntry
        {
            Timestamp = new DateTime(2026, 2, 7, 14, 32, 0),
            Type = "HR",
            Value = "80"
        });

        Assert.Contains("\"2026-02-07T14:32:00\"", json, StringComparison.Ordinal);
        var entry = JsonSerializer.Deserialize<MeasurementTimeSeriesEntry>(json);
        Assert.Equal(new DateTime(2026, 2, 7, 14, 32, 0), entry!.Timestamp);
    }

    [Fact]
    public void MeasurementTimeSeriesEntry_ConvertsLegacyUtc()
    {
        var entry = JsonSerializer.Deserialize<MeasurementTimeSeriesEntry>(
            """{"Timestamp":"2026-02-07T13:32:00.000Z","Type":"HR","Value":"80"}""");

        Assert.Equal(new DateTime(2026, 2, 7, 14, 32, 0), entry!.Timestamp);
    }

    [Fact]
    public void TimeField_AcceptsMidnight()
    {
        var element = new Element { Name = "Ende", ID = "end" };
        var filled = new FilledElements { Value = new List<string?> { "00:00:00.000" } };

        Assert.True(new Time(element, filled, null).ValidateFilledElements());
    }

    [Fact]
    public void TimeField_RejectsDateOnly()
    {
        var element = new Element { Name = "Ende", ID = "end" };
        var filled = new FilledElements { Value = new List<string?> { "2026-02-07" } };

        Assert.False(new Time(element, filled, null).ValidateFilledElements());
    }

    [Fact]
    public void AlarmAutofill_AcceptsDiveraLegacyValue_WithDayAboveTwelve()
    {
        var element = new Element
        {
            Name = "alarm",
            Options = new List<string> { JsonSerializer.Serialize(new OptionClass { Type = "Alarmzeit" }) }
        };
        var filled = new FilledElements
        {
            Value = new List<string?> { JsonSerializer.Serialize(new ValueClass { Type = "Alarmzeit", Value = "15.02.2026 14:32" }) }
        };

        Assert.True(new AlarmAutofill(element, filled, null).ValidateFilledElements());
    }
}
