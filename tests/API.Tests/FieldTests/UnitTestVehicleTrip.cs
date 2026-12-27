using HVO.Domain;
using HVO.Fields;

namespace API.Tests.FieldTests;

public class UnitTestVehicleTrip
{
    private static Element MakeElement() => new() { Name = "Fahrtenbuch", ID = "trip-1", Type = "VehicleTrip" };

    private static FilledElements MakeFilled(
        string vehicleId = "5c3b1a2e-1111-4a2b-9c3d-000000000001",
        string? vehicleLabel = "1/83-1",
        string start = "12345",
        string end = "12390",
        string usageStart = "2026-09-07T08:00:00",
        string usageEnd = "2026-09-07T09:30:00",
        string purpose = "Übungsdienst",
        string? driverUserId = "5c3b1a2e-2222-4a2b-9c3d-000000000001",
        string? driverName = "Max Mustermann",
        string? coDriverUserId = null,
        string? coDriverName = null)
    {
        var values = new List<string?>
        {
            $"{{\"Type\":\"VehicleId\",\"Value\":\"{vehicleId}\"}}",
            $"{{\"Type\":\"Start\",\"Value\":\"{start}\"}}",
            $"{{\"Type\":\"End\",\"Value\":\"{end}\"}}",
            $"{{\"Type\":\"UsageStart\",\"Value\":\"{usageStart}\"}}",
            $"{{\"Type\":\"UsageEnd\",\"Value\":\"{usageEnd}\"}}",
            $"{{\"Type\":\"Purpose\",\"Value\":\"{purpose}\"}}"
        };

        if (vehicleLabel != null)
            values.Add($"{{\"Type\":\"VehicleLabel\",\"Value\":\"{vehicleLabel}\"}}");
        if (driverUserId != null)
            values.Add($"{{\"Type\":\"DriverUserId\",\"Value\":\"{driverUserId}\"}}");
        if (driverName != null)
            values.Add($"{{\"Type\":\"DriverName\",\"Value\":\"{driverName}\"}}");
        if (coDriverUserId != null)
            values.Add($"{{\"Type\":\"CoDriverUserId\",\"Value\":\"{coDriverUserId}\"}}");
        if (coDriverName != null)
            values.Add($"{{\"Type\":\"CoDriverName\",\"Value\":\"{coDriverName}\"}}");

        return new FilledElements { Value = values };
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenNameSet()
    {
        var field = new VehicleTrip(MakeElement(), null, false);

        Assert.True(field.ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenNameMissing()
    {
        var element = new Element { Name = "", ID = "trip-1", Type = "VehicleTrip" };
        var field = new VehicleTrip(element, null, false);

        Assert.False(field.ValidateTemplate());
    }

    private static Element MakeElementWithPurposeOptions(params string[] options)
    {
        var element = MakeElement();
        element.Options = options.ToList();
        return element;
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenPurposeOptionsSet()
    {
        var field = new VehicleTrip(MakeElementWithPurposeOptions("Dienstfahrt", "Testfahrt", "Einsatzfahrt"), null, false);

        Assert.True(field.ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnTrue_WhenPurposeOptionsEmpty()
    {
        var field = new VehicleTrip(MakeElementWithPurposeOptions(), null, false);

        Assert.True(field.ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenPurposeOptionBlank()
    {
        var field = new VehicleTrip(MakeElementWithPurposeOptions("Dienstfahrt", " "), null, false);

        Assert.False(field.ValidateTemplate());
    }

    [Fact]
    public void ValidateTemplate_ShouldReturnFalse_WhenPurposeOptionsDuplicate()
    {
        var field = new VehicleTrip(MakeElementWithPurposeOptions("Dienstfahrt", "Dienstfahrt "), null, false);

        Assert.False(field.ValidateTemplate());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenPurposeMatchesOption()
    {
        var element = MakeElementWithPurposeOptions("Dienstfahrt", "Testfahrt", "Einsatzfahrt");
        var field = new VehicleTrip(element, MakeFilled(purpose: "Testfahrt"), false);

        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenPurposeNotInOptions()
    {
        var element = MakeElementWithPurposeOptions("Dienstfahrt", "Testfahrt", "Einsatzfahrt");
        var field = new VehicleTrip(element, MakeFilled(purpose: "Privatfahrt"), false);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenPurposeNotInOptionsEvenWithOwnText()
    {
        // OwnText is ignored here. With options, the purpose must be one of them.
        var element = MakeElementWithPurposeOptions("Dienstfahrt");
        element.OwnText = true;
        var field = new VehicleTrip(element, MakeFilled(purpose: "Privatfahrt"), false);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenNoPurposeOptionsAndFreeText()
    {
        var field = new VehicleTrip(MakeElementWithPurposeOptions(), MakeFilled(purpose: "Beliebiger Freitext"), false);

        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenAllRequiredFieldsValid()
    {
        var field = new VehicleTrip(MakeElement(), MakeFilled(), false);

        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenDriverHasNoSystemAccount()
    {
        // A guest without a user account
        var filled = MakeFilled(driverUserId: null, driverName: "Externer Helfer");
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenCoDriverHasNoSystemAccount()
    {
        var filled = MakeFilled(coDriverUserId: null, coDriverName: "Gast Mustermann");
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnTrue_WhenCoDriverIsRegisteredUser()
    {
        var filled = MakeFilled(coDriverUserId: "5c3b1a2e-1111-4a2b-9c3d-000000000003", coDriverName: "Erika Musterfrau");
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.True(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenDriverNameMissing()
    {
        var filled = MakeFilled(driverName: null);
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenCoDriverUserIdProvidedWithoutCoDriverName()
    {
        var filled = MakeFilled(coDriverUserId: "5c3b1a2e-1111-4a2b-9c3d-000000000003");
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenVehicleLabelMissing()
    {
        var filled = MakeFilled(vehicleLabel: null);
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenVehicleIdNotAGuid()
    {
        var filled = MakeFilled(vehicleId: "not-a-guid");
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenEndKmLessThanStartKm()
    {
        var filled = MakeFilled(start: "12390", end: "12345");
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenKmNonNumeric()
    {
        var filled = MakeFilled(start: "abc");
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenUsageEndBeforeUsageStart()
    {
        var filled = MakeFilled(usageStart: "2026-09-07T09:30:00", usageEnd: "2026-09-07T08:00:00");
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenUsageStartNotParseable()
    {
        var filled = MakeFilled(usageStart: "not-a-date");
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenPurposeMissing()
    {
        var filled = MakeFilled(purpose: "");
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenDriverUserIdNotAGuid()
    {
        var filled = MakeFilled(driverUserId: "not-a-guid");
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.False(field.ValidateFilledElements());
    }

    [Fact]
    public void ValidateFilledElements_ShouldReturnFalse_WhenEmpty()
    {
        var filled = new FilledElements { Value = new List<string?> { "" } };
        var field = new VehicleTrip(MakeElement(), filled, false);

        Assert.False(field.ValidateFilledElements());
    }
}
