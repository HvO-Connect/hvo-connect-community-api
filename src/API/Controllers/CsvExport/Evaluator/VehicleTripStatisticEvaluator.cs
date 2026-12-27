using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;

namespace API.Controllers.CsvExport.Evaluator;

public sealed class VehicleTripStatisticEvaluator
{
    public VehicleTripStatisticResult Evaluate(
        VehicleTripGroupBucket bucket,
        DateTimeOffset startTime,
        DateTimeOffset endTime)
    {
        ArgumentNullException.ThrowIfNull(bucket);

        // Adds up the distance of each trip, because trips are not always entered in chronological order.
        var totalKm = bucket.Trips.Sum(t => t.DrivenKm);

        const double AverageDaysPerMonth = 30.436875; // Average month
        // Full name, because this project also has a namespace called "Math".
        var totalDaysInRange = System.Math.Max(1.0, (endTime.Date - startTime.Date).TotalDays + 1);
        var monthsCount = System.Math.Max(1.0, totalDaysInRange / AverageDaysPerMonth);
        var averagePerMonth = totalKm / monthsCount;

        return new VehicleTripStatisticResult
        {
            GroupId = bucket.GroupId,
            GroupName = bucket.GroupName,
            VehicleId = bucket.VehicleId,
            Fahrzeugkennung = bucket.Fahrzeugkennung,
            Kennzeichen = bucket.Kennzeichen,
            CurrentOdometerKm = bucket.CurrentOdometerKm,
            StartTime = startTime,
            EndTime = endTime,
            TripCount = bucket.Trips.Count,
            TotalKm = totalKm,
            AveragePerMonth = averagePerMonth,
            Trips = bucket.Trips
        };
    }
}
