using API.Controllers.CsvExport.Models.Results;
using Xunit;
using static API.Tests.CsvExportTests.CsvExportFixtures;

namespace API.Tests.CsvExportTests;

// One test for each type of analysis, without OpenSearch and database.
public class FieldAnalysisStatisticEvaluatorTests
{
    private static readonly DateTimeOffset ProtocolDate = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void YesNo_ComputesDistributionIncludingLeer()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Bewusstsein vorhanden", "YesNo", 1);
        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true, "True"),
            CreateFieldValue("p2", 1, ProtocolDate, true, "True"),
            CreateFieldValue("p3", 1, ProtocolDate, true, "False"),
            CreateFieldValue("p4", 1, ProtocolDate, true, "")
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var distribution = Assert.IsType<DistributionFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "Ja").Count);
        Assert.Equal(50m, distribution.Values.Single(v => v.Value == "Ja").Percentage);
        Assert.Equal(1, distribution.Values.Single(v => v.Value == "Nein").Count);
        Assert.Equal(1, distribution.Values.Single(v => v.Value == "Leer").Count);
        Assert.Equal(3, evaluation.ProtocolIdsWithValue.Count);
        Assert.Equal(3, evaluation.EvaluatedValueCount);
        Assert.Equal(0, evaluation.InvalidValueCount);
    }

    [Fact]
    public void Checkbox_ComputesDistributionIncludingLeer()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Gurt angelegt", "Checkbox", 1);
        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true, "True"),
            CreateFieldValue("p2", 1, ProtocolDate, true, "False"),
            CreateFieldValue("p3", 1, ProtocolDate, true, "False"),
            CreateFieldValue("p4", 1, ProtocolDate, true, "")
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var distribution = Assert.IsType<DistributionFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(1, distribution.Values.Single(v => v.Value == "Aktiviert").Count);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "Nicht aktiviert").Count);
        Assert.Equal(1, distribution.Values.Single(v => v.Value == "Leer").Count);
    }

    [Fact]
    public void MultipleCheckbox_ComputesDistributionOfSelectedOptions()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Maßnahmen", "MultipleCheckbox", 1);
        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true, "Rot", "Blau"),
            CreateFieldValue("p2", 1, ProtocolDate, true, "Rot"),
            CreateFieldValue("p3", 1, ProtocolDate, true, "Blau")
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var distribution = Assert.IsType<DistributionFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "Rot").Count);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "Blau").Count);
        Assert.Equal(50m, distribution.Values.Single(v => v.Value == "Rot").Percentage);
    }

    [Fact]
    public void Singleselect_ComputesDistribution()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Auswahl", "Singleselect", 1);
        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true, "A"),
            CreateFieldValue("p2", 1, ProtocolDate, true, "A"),
            CreateFieldValue("p3", 1, ProtocolDate, true, "B"),
            CreateFieldValue("p4", 1, ProtocolDate, true, "B")
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var distribution = Assert.IsType<DistributionFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "A").Count);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "B").Count);
    }

    [Fact]
    public void Multiselect_ComputesDistribution()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Mehrfachauswahl", "Multiselect", 1);
        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true, "X", "Y"),
            CreateFieldValue("p2", 1, ProtocolDate, true, "X"),
            CreateFieldValue("p3", 1, ProtocolDate, true, "Y")
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var distribution = Assert.IsType<DistributionFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "X").Count);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "Y").Count);
    }

    [Fact]
    public void SingleUser_ComputesDistribution()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Verantwortlich", "SingleUser", 1);
        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true, "Alice"),
            CreateFieldValue("p2", 1, ProtocolDate, true, "Alice"),
            CreateFieldValue("p3", 1, ProtocolDate, true, "Bob"),
            CreateFieldValue("p4", 1, ProtocolDate, true, "Bob")
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var distribution = Assert.IsType<DistributionFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "Alice").Count);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "Bob").Count);
    }

    [Fact]
    public void MultipleUser_ComputesDistribution()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Beteiligte", "MultipleUser", 1);
        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true, "Alice", "Bob"),
            CreateFieldValue("p2", 1, ProtocolDate, true, "Alice"),
            CreateFieldValue("p3", 1, ProtocolDate, true, "Bob")
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var distribution = Assert.IsType<DistributionFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "Alice").Count);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "Bob").Count);
    }

    [Fact]
    public void AlarmAutofill_EvaluatesOnlyMeldetext()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Alarmdaten", "AlarmAutofill", 1);
        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true,
                ValueClassJson("Stichwort", "VU"),
                ValueClassJson("Meldetext", "A")),
            CreateFieldValue("p2", 1, ProtocolDate, true,
                ValueClassJson("Stichwort", "Brand"),
                ValueClassJson("Meldetext", "A")),
            CreateFieldValue("p3", 1, ProtocolDate, true,
                ValueClassJson("Meldetext", "B")),
            CreateFieldValue("p4", 1, ProtocolDate, true,
                ValueClassJson("Meldetext", "B"))
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var distribution = Assert.IsType<DistributionFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(2, distribution.Values.Count);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "A").Count);
        Assert.Equal(2, distribution.Values.Single(v => v.Value == "B").Count);
        Assert.Equal(4, evaluation.EvaluatedValueCount);
        Assert.DoesNotContain(distribution.Values, v => v.Value is "VU" or "Brand");
    }

    [Fact]
    public void Measurement_ComputesPerParameterStats_SplitsBloodPressure_AndCountsBzSpecialValuesOnly()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Vitalwerte", "Measurement", 1);
        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true,
                ValueClassJson("Puls", "72"),
                ValueClassJson("NIBP", "120/80"),
                ValueClassJson("BZ", "95")),
            CreateFieldValue("p2", 1, ProtocolDate, true,
                ValueClassJson("Puls", "80"),
                ValueClassJson("NIBP", "130"),
                ValueClassJson("BZ", "LOW"))
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var measurement = Assert.IsType<MeasurementFieldAnalysisData>(evaluation.Analysis);

        var puls = measurement.Measurements.Single(m => m.Type == "Puls");
        Assert.Equal(2, puls.Statistics.ValidValueCount);
        Assert.Equal(72m, puls.Statistics.Minimum);
        Assert.Equal(80m, puls.Statistics.Maximum);
        Assert.Null(puls.Statistics.Sum); // The sum of measured values makes no sense
        Assert.Equal(0, puls.LowCount);
        Assert.Equal(0, puls.HighCount);

        var systolic = measurement.Measurements.Single(m => m.Type == "NIBP (systolisch)");
        var diastolic = measurement.Measurements.Single(m => m.Type == "NIBP (diastolisch)");
        Assert.Equal(2, systolic.Statistics.ValidValueCount); // 120 from "120/80" and 130
        Assert.Equal(1, diastolic.Statistics.ValidValueCount); // 80 from "120/80"

        var nibpIndexSystolic = measurement.Measurements.ToList().FindIndex(m => m.Type == "NIBP (systolisch)");
        var nibpIndexDiastolic = measurement.Measurements.ToList().FindIndex(m => m.Type == "NIBP (diastolisch)");
        Assert.True(nibpIndexSystolic < nibpIndexDiastolic);

        var bz = measurement.Measurements.Single(m => m.Type == "BZ");
        Assert.Equal(1, bz.Statistics.ValidValueCount); // "LOW" is not a number
        Assert.Equal(1, bz.LowCount);
        Assert.Equal(0, bz.HighCount);
    }

    [Fact]
    public void MeasurementTimeSeries_PoolsAllReadingsAcrossProtocols()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Puls-Verlauf", "MeasurementTimeSeries", 1);
        var t0 = new DateTime(2026, 1, 1, 8, 0, 0);

        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true,
                MeasurementTimeSeriesJson("Puls", "70", t0),
                MeasurementTimeSeriesJson("Puls", "75", t0.AddMinutes(5)),
                MeasurementTimeSeriesJson("Puls", "80", t0.AddMinutes(10))),
            CreateFieldValue("p2", 1, ProtocolDate, true,
                MeasurementTimeSeriesJson("Puls", "90", t0),
                MeasurementTimeSeriesJson("Puls", "95", t0.AddMinutes(5)))
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var measurement = Assert.IsType<MeasurementFieldAnalysisData>(evaluation.Analysis);
        var puls = measurement.Measurements.Single(m => m.Type == "Puls");

        Assert.Equal(5, puls.Statistics.ValidValueCount);
        Assert.Equal(70m, puls.Statistics.Minimum);
        Assert.Equal(95m, puls.Statistics.Maximum);
        Assert.Equal(82m, puls.Statistics.Average);
        Assert.Equal(80m, puls.Statistics.Median);
    }

    [Fact]
    public void Personaldata_ParsesGermanDayMonthFormat_WithoutDayMonthAmbiguity()
    {
        // The German date is November 3, not March 11. The age is only correct if it is read this way.
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Patientendaten", "Personaldata", 1);
        var protocolDate = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

        var values = new[]
        {
            CreateFieldValue("p1", 1, protocolDate, true, ValueClassJson("Birthday", "3.11.1985"))
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var personalData = Assert.IsType<PersonalDataFieldAnalysisData>(evaluation.Analysis);
        Assert.NotNull(personalData.Age);
        Assert.Equal(1, personalData.Age!.ValidValueCount);
        Assert.Equal(40m, personalData.Age.Minimum);
    }

    [Fact]
    public void Personaldata_InsuranceCardValues_DoNotAffectAge()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Patientendaten", "Personaldata", 1);
        var protocolDate = new DateTimeOffset(2024, 1, 15, 0, 0, 0, TimeSpan.Zero);

        var values = new[]
        {
            CreateFieldValue("p1", 1, protocolDate, true,
                ValueClassJson("Firstname", "Max"),
                ValueClassJson("Lastname", "Mustermann"),
                ValueClassJson("Birthday", "2000-01-15"),
                ValueClassJson("Gender", "M"),
                ValueClassJson("InsuranceName", "AOK BY"),
                ValueClassJson("InsuranceIk", "108310400"),
                ValueClassJson("InsuranceNumber", "A123456780"))
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var personalData = Assert.IsType<PersonalDataFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(1, personalData.Age!.ValidValueCount);
        Assert.Equal(24m, personalData.Age.Minimum);
        Assert.Equal(0, evaluation.InvalidValueCount);
    }

    [Fact]
    public void Personaldata_ComputesAgeFromBirthdayOnly_IgnoresOtherOptions()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Patientendaten", "Personaldata", 1);
        var protocol1Date = new DateTimeOffset(2024, 1, 15, 0, 0, 0, TimeSpan.Zero);
        var protocol2Date = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var values = new[]
        {
            CreateFieldValue("p1", 1, protocol1Date, true, ValueClassJson("Birthday", "2000-01-15")),
            CreateFieldValue("p2", 1, protocol2Date, true, ValueClassJson("Birthday", "1990-06-01")),
            CreateFieldValue("p3", 1, ProtocolDate, true, ValueClassJson("Gender", "W"))
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var personalData = Assert.IsType<PersonalDataFieldAnalysisData>(evaluation.Analysis);
        Assert.NotNull(personalData.Age);
        Assert.Null(personalData.Gender);
        Assert.Equal(2, personalData.Age!.ValidValueCount);
        Assert.Equal(24m, personalData.Age.Minimum);
        Assert.Equal(33m, personalData.Age.Maximum);
        Assert.Equal(28.5m, personalData.Age.Average);
        Assert.Equal(28.5m, personalData.Age.Median);
    }

    [Fact]
    public void InjuryMap_ComputesLabelDistributionAndMarkerCountPerProtocol()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Verletzungen", "InjuryMap", 1);

        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true,
                InjuryMapJson("Schürfwunde"),
                InjuryMapJson("Prellung")),
            CreateFieldValue("p2", 1, ProtocolDate, true,
                InjuryMapJson("Schürfwunde")),
            CreateFieldValue("p3", 1, ProtocolDate, true,
                InjuryMapJson("Prellung")),
            CreateFieldValue("p4", 1, ProtocolDate, true)
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var composite = Assert.IsType<CompositeFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(2, composite.Items.Count);

        var labels = Assert.IsType<DistributionFieldAnalysisData>(
            composite.Items.Single(i => i.Type == "Labels").Analysis);
        Assert.Equal(2, labels.Values.Single(v => v.Value == "Schürfwunde").Count);
        Assert.Equal(2, labels.Values.Single(v => v.Value == "Prellung").Count);

        // Protocols without a marker also count.
        var markerCount = Assert.IsType<NumericFieldAnalysisData>(
            composite.Items.Single(i => i.Type == "MarkerCount").Analysis);
        Assert.Equal(4, markerCount.ValidValueCount);
        Assert.Equal(0m, markerCount.Minimum);
        Assert.Equal(2m, markerCount.Maximum);
        Assert.Equal(1m, markerCount.Median);

        // Only protocols with at least one marker
        Assert.Equal(3, evaluation.ProtocolIdsWithValue.Count);
    }

    [Fact]
    public void VolumeIn_SumsTotalVolumePerProtocol_AndAcrossProtocols()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Infusionen", "VolumeIn", 1);

        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true,
                VolumeEntryJson("Infusion", 500m, "ml"),
                VolumeEntryJson("Bolus", 0.5m, "l")), // 500 ml + 500 ml
            CreateFieldValue("p2", 1, ProtocolDate, true,
                VolumeEntryJson("OralIntake", 200m, "ml"))
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var numeric = Assert.IsType<NumericFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(2, numeric.ValidValueCount);
        Assert.Equal(1200m, numeric.Sum);
        Assert.Equal(200m, numeric.Minimum);
        Assert.Equal(1000m, numeric.Maximum);
        Assert.Equal(600m, numeric.Average);
        Assert.Equal(600m, numeric.Median);
        Assert.Equal("ml", numeric.Unit);
    }

    [Fact]
    public void VolumeOut_SumsTotalVolumePerProtocol_AndAcrossProtocols()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Ausscheidungen", "VolumeOut", 1);

        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true, VolumeEntryJson("Urine", 300m, "ml")),
            CreateFieldValue("p2", 1, ProtocolDate, true, VolumeEntryJson("BloodLoss", 50m, "ml"))
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var numeric = Assert.IsType<NumericFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(2, numeric.ValidValueCount);
        Assert.Equal(350m, numeric.Sum);
        Assert.Equal(50m, numeric.Minimum);
        Assert.Equal(300m, numeric.Maximum);
        Assert.Equal(175m, numeric.Average);
    }

    [Fact]
    public void MultipleAidServices_CountsEntriesPerProtocol_IncludingZeroCountProtocols()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Hilfeleistungen", "MultipleAidServices", 1);

        var values = new[]
        {
            CreateFieldValue("p1", 1, ProtocolDate, true,
                MultipleAidEntryJson("Max Mustermann", "10:00", "Erste Hilfe"),
                MultipleAidEntryJson("Erika Musterfrau", "10:15", "Betreuung"),
                MultipleAidEntryJson(null, null, null)),
            CreateFieldValue("p2", 1, ProtocolDate, true),
            CreateFieldValue("p3", 1, ProtocolDate, true)
        };

        var evaluation = evaluator.EvaluateField(field, values);

        var numeric = Assert.IsType<NumericFieldAnalysisData>(evaluation.Analysis);
        Assert.Equal(3, numeric.ValidValueCount);
        Assert.Equal(2m, numeric.Sum);
        Assert.Equal(0m, numeric.Minimum);
        Assert.Equal(2m, numeric.Maximum);
        Assert.Equal(1, evaluation.ProtocolIdsWithValue.Count);
    }

    [Theory]
    [InlineData("Text")]
    [InlineData("SmallText")]
    [InlineData("ProcessNumber")]
    [InlineData("Date")]
    [InlineData("Time")]
    [InlineData("Timestamp")]
    [InlineData("DateTime")]
    public void FieldTypesWithoutStatistics_ThrowNotSupportedException(string fieldType)
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Feld", fieldType, 1);
        var values = new[] { CreateFieldValue("p1", 1, ProtocolDate, true, "irrelevant") };

        Assert.Throws<NotSupportedException>(() => evaluator.EvaluateField(field, values));
    }

    [Fact]
    public void Odometer_ThrowsNotSupportedException_BecauseItHasItsOwnDedicatedExport()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Kilometerstand", "Odometer", 1);
        var values = new[] { CreateFieldValue("p1", 1, ProtocolDate, true, "irrelevant") };

        Assert.Throws<NotSupportedException>(() => evaluator.EvaluateField(field, values));
    }

    [Fact]
    public void UnknownFieldType_ThrowsNotSupportedException()
    {
        var evaluator = CreateEvaluator();
        var field = CreateFieldDefinition("f1", "Zukünftiges Feld", "SomeFutureFieldType", 1);
        var values = new[] { CreateFieldValue("p1", 1, ProtocolDate, true, "irrelevant") };

        Assert.Throws<NotSupportedException>(() => evaluator.EvaluateField(field, values));
    }
}
