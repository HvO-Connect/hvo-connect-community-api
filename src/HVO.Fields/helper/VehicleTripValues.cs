using HVO.Domain;

namespace HVO.Fields;

// Reads the values of a VehicleTrip field.
public sealed class VehicleTripValues
{
    public string? VehicleId { get; private init; }
    public string? VehicleLabel { get; private init; }
    public string? Start { get; private init; }
    public string? End { get; private init; }
    public string? UsageStart { get; private init; }
    public string? UsageEnd { get; private init; }
    public string? Purpose { get; private init; }
    public string? DriverUserId { get; private init; }
    public string? DriverName { get; private init; }
    public string? CoDriverUserId { get; private init; }
    public string? CoDriverName { get; private init; }

    public static VehicleTripValues FromFilledElement(FilledElements? filledElement)
    {
        string? vehicleId = null, vehicleLabel = null, start = null, end = null;
        string? usageStart = null, usageEnd = null, purpose = null;
        string? driverUserId = null, driverName = null, coDriverUserId = null, coDriverName = null;

        foreach (var raw in filledElement?.Value ?? Enumerable.Empty<string?>())
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;

            ValueClass? lv;
            try
            {
                lv = System.Text.Json.JsonSerializer.Deserialize<ValueClass>(raw);
            }
            catch
            {
                continue; // Not every value is JSON.
            }

            if (lv?.Type == null) continue;

            if (string.Equals(lv.Type, "VehicleId", StringComparison.OrdinalIgnoreCase)) vehicleId = lv.Value?.Trim();
            else if (string.Equals(lv.Type, "VehicleLabel", StringComparison.OrdinalIgnoreCase)) vehicleLabel = lv.Value?.Trim();
            else if (string.Equals(lv.Type, "Start", StringComparison.OrdinalIgnoreCase)) start = lv.Value?.Trim();
            else if (string.Equals(lv.Type, "End", StringComparison.OrdinalIgnoreCase)) end = lv.Value?.Trim();
            else if (string.Equals(lv.Type, "UsageStart", StringComparison.OrdinalIgnoreCase)) usageStart = lv.Value?.Trim();
            else if (string.Equals(lv.Type, "UsageEnd", StringComparison.OrdinalIgnoreCase)) usageEnd = lv.Value?.Trim();
            else if (string.Equals(lv.Type, "Purpose", StringComparison.OrdinalIgnoreCase)) purpose = lv.Value?.Trim();
            else if (string.Equals(lv.Type, "DriverUserId", StringComparison.OrdinalIgnoreCase)) driverUserId = lv.Value?.Trim();
            else if (string.Equals(lv.Type, "DriverName", StringComparison.OrdinalIgnoreCase)) driverName = lv.Value?.Trim();
            else if (string.Equals(lv.Type, "CoDriverUserId", StringComparison.OrdinalIgnoreCase)) coDriverUserId = lv.Value?.Trim();
            else if (string.Equals(lv.Type, "CoDriverName", StringComparison.OrdinalIgnoreCase)) coDriverName = lv.Value?.Trim();
        }

        return new VehicleTripValues
        {
            VehicleId = vehicleId,
            VehicleLabel = vehicleLabel,
            Start = start,
            End = end,
            UsageStart = usageStart,
            UsageEnd = usageEnd,
            Purpose = purpose,
            DriverUserId = driverUserId,
            DriverName = driverName,
            CoDriverUserId = coDriverUserId,
            CoDriverName = coDriverName
        };
    }
}
