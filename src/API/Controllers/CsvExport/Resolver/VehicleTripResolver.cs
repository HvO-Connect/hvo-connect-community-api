using API.Controllers.CsvExport.Models.Internal;
using API.Data;
using HVO.Domain;
using HVO.Domain.Data;
using Microsoft.EntityFrameworkCore;

namespace API.Controllers.CsvExport.Resolver;

// Loads the trips of all vehicles of a group. A vehicle belongs to exactly one group.
public sealed class VehicleTripResolver
{
    private readonly ApplicationDbContext _dbContext;

    public VehicleTripResolver(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<VehicleTripGroupBucket>> ResolveAsync(
        UserEntity user,
        Guid groupId,
        DateTimeOffset startTime,
        DateTimeOffset endTime,
        bool onlyOwnGroup,
        CancellationToken cancellationToken)
    {
        if (startTime.Date > endTime.Date)
        {
            throw new ArgumentException("Start time cannot be after end time.", nameof(startTime));
        }

        var (normalizedStart, normalizedEnd) = ProtocolResolver.NormalizeToFullDays(startTime, endTime);

        // Trips are stored in local time, so the range must not be converted to UTC.
        var startDate = normalizedStart.DateTime;
        var endDate = normalizedEnd.DateTime;

        var authorizedGroupIds = GroupAccessHelper.GetStatisticGroupIds(
            user,
            _dbContext,
            includeChildGroups: !onlyOwnGroup).ToHashSet();

        if (!authorizedGroupIds.Contains(groupId))
        {
            throw new UnauthorizedAccessException("User has no permission to read statistics for this group.");
        }

        // Only the group and its subgroups, not all groups of the user.
        var subtreeEdges = await GroupAccessHelper.GetDescendantParentChildLinks(
            _dbContext, groupId, includeArchivedGroups: true, cancellationToken).ConfigureAwait(false);

        var targetGroupIds = subtreeEdges
            .Select(e => e.ChildId)
            .Append(groupId)
            .Where(authorizedGroupIds.Contains)
            .ToHashSet();

        var vehicles = await _dbContext.Vehicles
            .AsNoTracking()
            .Where(v => targetGroupIds.Contains(v.GroupId) && !v.IsArchived)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        if (vehicles.Count == 0)
        {
            return Array.Empty<VehicleTripGroupBucket>();
        }

        var vehicleIds = vehicles.Select(v => v.Id).ToHashSet();

        var trips = await _dbContext.VehicleTripEntries
            .AsNoTracking()
            .Where(e => vehicleIds.Contains(e.VehicleId) && e.UsageStart >= startDate && e.UsageStart <= endDate)
            .OrderBy(e => e.UsageStart)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var tripsByVehicle = trips
            .GroupBy(t => t.VehicleId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ResolvedVehicleTrip>)g.Select(t => new ResolvedVehicleTrip
            {
                UsageStart = t.UsageStart,
                UsageEnd = t.UsageEnd,
                Purpose = t.Purpose,
                DriverName = t.DriverName,
                CoDriverName = t.CoDriverName,
                StartKm = t.StartKm,
                EndKm = t.EndKm,
                DrivenKm = t.DrivenKm
            }).ToList());

        // Only groups with vehicles get a folder in the ZIP.
        var vehicleGroupIds = vehicles.Select(v => v.GroupId).ToHashSet();

        var groupNames = await GroupDisplayNames.DisambiguateAsync(
            _dbContext,
            await _dbContext.Groups
                .AsNoTracking()
                .Where(g => vehicleGroupIds.Contains(g.Id))
                .ToDictionaryAsync(g => g.Id, g => g.Name, cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

        return vehicles
            .Select(v => new VehicleTripGroupBucket
            {
                GroupId = v.GroupId,
                GroupName = groupNames.TryGetValue(v.GroupId, out var groupName) ? groupName : v.GroupId.ToString(),
                VehicleId = v.Id,
                Fahrzeugkennung = v.Fahrzeugkennung,
                Kennzeichen = v.Kennzeichen,
                CurrentOdometerKm = v.CurrentOdometerKm,
                Trips = tripsByVehicle.TryGetValue(v.Id, out var list) ? list : Array.Empty<ResolvedVehicleTrip>()
            })
            .OrderBy(b => b.GroupName, StringComparer.Ordinal)
            .ThenBy(b => b.Fahrzeugkennung, StringComparer.Ordinal)
            .ToList();
    }
}
