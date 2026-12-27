using API.Controllers.RequestTypes;
using API.Data;
using API.Data.Mappers.VehicleMapperDTOs;
using API.Filters;
using Asp.Versioning;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace API.Controllers;

// A vehicle belongs to exactly one group and is managed there.
// With IsSharedWithSubgroups, subgroups can also select it.
[ApiController]
[ApiVersion(1.0)]
[Route("v{version:apiVersion}/vehicle")]
[EncryptedRequest(Required = true)]
[E2eeBinaryRequest]
public class VehicleController : ControllerBase
{
    private readonly ILogger<VehicleController> _logger;
    private readonly ApplicationDbContext _dbContext;
    private readonly Data.Mappers.VehicleMapper _vehicleMapper = new();

    private static readonly string[] ManageVehiclesPermission = { PermissionIdentifiers.ManageVehicles };
    private static readonly string[] WriteProtocolsPermission = { PermissionIdentifiers.WriteProtocols };

    public VehicleController(ILogger<VehicleController> logger, ApplicationDbContext dbContext)
    {
        _logger = logger;
        _dbContext = dbContext;
    }

    [HttpGet, Route("group/{groupId:guid}"), Authorize]
    public async Task<Results<Ok<IEnumerable<VehicleDTO>>, ForbidHttpResult>> GetVehiclesForGroup([FromRoute] Guid groupId)
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        if (!await IsManageAuthorizedForVehicleGroupAsync(user, groupId))
            return TypedResults.Forbid();

        // Archived vehicles are not returned. Unavailable ones are, so that a manager can make them available again.
        var vehicles = await _dbContext.Vehicles.AsNoTracking()
            .Where(v => v.GroupId == groupId && !v.IsArchived)
            .OrderBy(v => v.Fahrzeugkennung)
            .ToListAsync(HttpContext.RequestAborted);

        return TypedResults.Ok(vehicles.Select(_vehicleMapper.VehicleToVehicleDTO));
    }

    [HttpGet, Route("group/{groupId:guid}/picker"), Authorize]
    public async Task<Results<Ok<IEnumerable<VehicleDTO>>, ForbidHttpResult>> GetVehiclesForGroupPicker([FromRoute] Guid groupId)
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        if (!GroupAccessHelper.IsAuthorizedForGroup(user, groupId, _dbContext, standardPermissions: WriteProtocolsPermission))
            return TypedResults.Forbid();

        var ancestorGroupIds = await GroupAccessHelper.GetAncestorGroupIds(_dbContext, groupId, ct: HttpContext.RequestAborted);

        var vehicles = await _dbContext.Vehicles.AsNoTracking()
            .Where(v => (v.GroupId == groupId || (v.IsSharedWithSubgroups && ancestorGroupIds.Contains(v.GroupId)))
                && !v.IsArchived && v.IsAvailable)
            .OrderBy(v => v.Fahrzeugkennung)
            .ToListAsync(HttpContext.RequestAborted);

        return TypedResults.Ok(vehicles.Select(_vehicleMapper.VehicleToVehicleDTO));
    }

    [HttpGet, Route("{vehicleId:guid}"), Authorize]
    public async Task<Results<Ok<VehicleDTO>, NotFound<string>, ForbidHttpResult>> GetVehicle(
        [FromRoute] Guid vehicleId,
        [FromQuery] Guid? groupId = null)
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var vehicle = await _dbContext.Vehicles
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == vehicleId, HttpContext.RequestAborted);

        if (vehicle is null)
            return TypedResults.NotFound("Vehicle not found");

        if (!await IsAuthorizedForVehicleGroupAsync(user, vehicle, groupId, HttpContext.RequestAborted))
            return TypedResults.Forbid();

        return TypedResults.Ok(_vehicleMapper.VehicleToVehicleDTO(vehicle));
    }

    [HttpPost, Route("group/{groupId:guid}"), Authorize]
    public async Task<Results<Ok<VehicleDTO>, NotFound<string>, BadRequest<string>, ForbidHttpResult>> CreateVehicle(
        [FromRoute] Guid groupId,
        [FromBody] CreateVehicleRequest request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Fahrzeugkennung))
            return TypedResults.BadRequest("Fahrzeugkennung is required.");

        if (string.IsNullOrWhiteSpace(request.Kennzeichen))
            return TypedResults.BadRequest("Kennzeichen is required.");

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var authorizedGroups = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            _dbContext,
            requiredGroupPermissions: ManageVehiclesPermission,
            ignoreGroupMembership: true,
            observeParentsAndAdd: true
        );

        if (!authorizedGroups.Contains(groupId))
            return TypedResults.Forbid();

        var groupExists = await _dbContext.Groups.AsNoTracking().AnyAsync(g => g.Id == groupId, HttpContext.RequestAborted);
        if (!groupExists)
            return TypedResults.NotFound("Group not found");

        var vehicle = new Vehicle
        {
            Id = Guid.NewGuid(),
            GroupId = groupId,
            Fahrzeugkennung = request.Fahrzeugkennung.Trim(),
            Kennzeichen = request.Kennzeichen.Trim(),
            ResponsibleUserId = request.ResponsibleUserId,
            InitialOdometerKm = request.InitialOdometerKm,
            CurrentOdometerKm = request.InitialOdometerKm,
            IsSharedWithSubgroups = request.IsSharedWithSubgroups
        };

        _logger.LogInformation("Creating vehicle '{Fahrzeugkennung}' for group {GroupId}", vehicle.Fahrzeugkennung, groupId);

        _dbContext.Vehicles.Add(vehicle);
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);

        return TypedResults.Ok(_vehicleMapper.VehicleToVehicleDTO(vehicle));
    }

    [HttpPut, Route("{vehicleId:guid}"), Authorize]
    public async Task<Results<Ok<VehicleDTO>, NotFound<string>, BadRequest<string>, ForbidHttpResult>> UpdateVehicle(
        [FromRoute] Guid vehicleId,
        [FromBody] UpdateVehicleRequest request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Fahrzeugkennung))
            return TypedResults.BadRequest("Fahrzeugkennung is required.");

        if (string.IsNullOrWhiteSpace(request.Kennzeichen))
            return TypedResults.BadRequest("Kennzeichen is required.");

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var vehicle = await _dbContext.Vehicles.FirstOrDefaultAsync(v => v.Id == vehicleId, HttpContext.RequestAborted);
        if (vehicle is null)
            return TypedResults.NotFound("Vehicle not found");

        if (!await IsManageAuthorizedForVehicleGroupAsync(user, vehicle.GroupId))
            return TypedResults.Forbid();

        vehicle.Fahrzeugkennung = request.Fahrzeugkennung.Trim();
        vehicle.Kennzeichen = request.Kennzeichen.Trim();
        vehicle.ResponsibleUserId = request.ResponsibleUserId;
        // Only a date, so the local day is stored as 00:00 UTC.
        vehicle.NextMonthEndCheckDueDate = request.NextMonthEndCheckDueDate is { } due
            ? new DateTimeOffset(due.Date, TimeSpan.Zero)
            : null;
        vehicle.IsSharedWithSubgroups = request.IsSharedWithSubgroups;

        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);

        return TypedResults.Ok(_vehicleMapper.VehicleToVehicleDTO(vehicle));
    }

    [HttpPost, Route("{vehicleId:guid}/archive"), Authorize]
    public Task<Results<Ok<VehicleDTO>, NotFound<string>, ForbidHttpResult>> ArchiveVehicle([FromRoute] Guid vehicleId)
        => SetArchivedAsync(vehicleId, true);

    [HttpPost, Route("{vehicleId:guid}/unarchive"), Authorize]
    public Task<Results<Ok<VehicleDTO>, NotFound<string>, ForbidHttpResult>> UnarchiveVehicle([FromRoute] Guid vehicleId)
        => SetArchivedAsync(vehicleId, false);

    private async Task<Results<Ok<VehicleDTO>, NotFound<string>, ForbidHttpResult>> SetArchivedAsync(Guid vehicleId, bool archived)
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var vehicle = await _dbContext.Vehicles.FirstOrDefaultAsync(v => v.Id == vehicleId, HttpContext.RequestAborted);
        if (vehicle is null)
            return TypedResults.NotFound("Vehicle not found");

        if (!await IsManageAuthorizedForVehicleGroupAsync(user, vehicle.GroupId))
            return TypedResults.Forbid();

        vehicle.IsArchived = archived;
        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);

        return TypedResults.Ok(_vehicleMapper.VehicleToVehicleDTO(vehicle));
    }

    [HttpPost, Route("{vehicleId:guid}/unavailable"), Authorize]
    public async Task<Results<Ok<VehicleDTO>, NotFound<string>, BadRequest<string>, ForbidHttpResult>> SetVehicleUnavailable(
        [FromRoute] Guid vehicleId,
        [FromBody] SetVehicleUnavailableRequest request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Reason))
            return TypedResults.BadRequest("Reason is required.");

        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var vehicle = await _dbContext.Vehicles.FirstOrDefaultAsync(v => v.Id == vehicleId, HttpContext.RequestAborted);
        if (vehicle is null)
            return TypedResults.NotFound("Vehicle not found");

        if (!await IsManageAuthorizedForVehicleGroupAsync(user, vehicle.GroupId))
            return TypedResults.Forbid();

        vehicle.IsAvailable = false;
        vehicle.UnavailableReason = request.Reason.Trim();
        vehicle.UnavailableSince = DateTimeOffset.UtcNow;

        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);

        return TypedResults.Ok(_vehicleMapper.VehicleToVehicleDTO(vehicle));
    }

    [HttpPost, Route("{vehicleId:guid}/available"), Authorize]
    public async Task<Results<Ok<VehicleDTO>, NotFound<string>, ForbidHttpResult>> SetVehicleAvailable([FromRoute] Guid vehicleId)
    {
        var loggedInUserResult = await HttpContext.GetLoggedInUserAsync(_dbContext);
        if (!loggedInUserResult.IsSuccessful)
            return TypedResults.Forbid();

        var user = loggedInUserResult.Value;

        var vehicle = await _dbContext.Vehicles.FirstOrDefaultAsync(v => v.Id == vehicleId, HttpContext.RequestAborted);
        if (vehicle is null)
            return TypedResults.NotFound("Vehicle not found");

        if (!await IsManageAuthorizedForVehicleGroupAsync(user, vehicle.GroupId))
            return TypedResults.Forbid();

        vehicle.IsAvailable = true;
        vehicle.UnavailableReason = null;
        vehicle.UnavailableSince = null;

        await _dbContext.SaveChangesAsync(HttpContext.RequestAborted);

        return TypedResults.Ok(_vehicleMapper.VehicleToVehicleDTO(vehicle));
    }

    // A vehicle is visible for users who can write protocols in its group or manage its vehicles.
    // With a groupId, vehicles that a parent group shares with this group are also visible, like in
    // GetVehiclesForGroupPicker.
    private async Task<bool> IsAuthorizedForVehicleGroupAsync(UserEntity user, Vehicle vehicle, Guid? contextGroupId, CancellationToken ct)
    {
        if (GroupAccessHelper.IsAuthorizedForGroup(user, vehicle.GroupId, _dbContext, standardPermissions: WriteProtocolsPermission))
            return true;

        if (await IsManageAuthorizedForVehicleGroupAsync(user, vehicle.GroupId))
            return true;

        if (contextGroupId.HasValue && vehicle.IsSharedWithSubgroups)
        {
            var contextAuthorized =
                GroupAccessHelper.IsAuthorizedForGroup(user, contextGroupId.Value, _dbContext, standardPermissions: WriteProtocolsPermission) ||
                await IsManageAuthorizedForVehicleGroupAsync(user, contextGroupId.Value);

            if (contextAuthorized)
            {
                var ancestors = await GroupAccessHelper.GetAncestorGroupIds(_dbContext, contextGroupId.Value, ct: ct);
                if (ancestors.Contains(vehicle.GroupId))
                    return true;
            }
        }

        return false;
    }

    private Task<bool> IsManageAuthorizedForVehicleGroupAsync(UserEntity user, Guid vehicleGroupId)
        => Task.FromResult(GetManageAuthorizedGroupIds(user).Contains(vehicleGroupId));

    // Also applies to subgroups if the user has EditHierarchy.
    private HashSet<Guid> GetManageAuthorizedGroupIds(UserEntity user)
        => GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            _dbContext,
            requiredGroupPermissions: ManageVehiclesPermission,
            ignoreGroupMembership: true,
            observeParentsAndAdd: true
        ).ToHashSet();
}
