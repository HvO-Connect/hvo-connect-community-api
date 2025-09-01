using System.Security.Claims;
using DotNext;
using Microsoft.EntityFrameworkCore;

namespace API.Data;

public static class ApiContextExtensions
{
    public static async Task<Result<UserEntity, ErrorCodes>> GetLoggedInUserAsync(this HttpContext httpContext,
        ApplicationDbContext dbContext)
    {
        var subjectGuid = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)
            ?.Value;

        if (subjectGuid is null)
        {
            return new(ErrorCodes.ClaimMissing);
        }

        var userIdIsValidGuid = Guid.TryParse(subjectGuid, out var userId);

        if (!userIdIsValidGuid)
            return new(ErrorCodes.InvalidClaim);

        IQueryable<UserEntity> userQuery;
        userQuery = dbContext.UserEntities
            .Include(x => x.OwnedGroups)

            .Include(x => x.AppRoles)
                .ThenInclude(x => x.Permissions)

            .Include(x => x.GroupRoles)
                .ThenInclude(x => x.Group)

            .Include(x => x.GroupRoles)
                    .ThenInclude(x => x.Permissions)

            .Include(x => x.MemberOfGroupEntities)
                .ThenInclude(x => x.GroupRoles)
                .ThenInclude(x => x.Permissions);

        var foundUser = await userQuery
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == userId,
                cancellationToken: httpContext.RequestAborted);

        if (foundUser is null)
        {
            return new(ErrorCodes.NotFound);
        }

        return foundUser;
    }

    public static Guid GetLoggedInUserId(this HttpContext httpContext)
    {
        var subjectGuid = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)
            ?.Value;

        if (subjectGuid is null)
        {
            return Guid.Empty;
        }

        var userIdIsValidGuid = Guid.TryParse(subjectGuid, out var userId);

        return !userIdIsValidGuid ? Guid.Empty : userId;
    }

    public enum ErrorCodes
    {
        NotFound,
        Unauthorized,
        ClaimMissing,
        InvalidClaim
    }
}
