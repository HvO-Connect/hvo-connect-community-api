using System.Security.Claims;
using DotNext;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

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

        var configuration = httpContext.RequestServices?.GetRequiredService<IConfiguration>() ?? new ConfigurationBuilder().Build();
        var provider = configuration["AuthProviderId"]?.Trim().ToLowerInvariant();

        var userIdIsValidGuid = Guid.TryParse(subjectGuid, out var userId);

        if (!userIdIsValidGuid && !string.Equals(provider, "hiorg", StringComparison.Ordinal))
        {
            return new(ErrorCodes.InvalidClaim);
        }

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

        UserEntity? foundUser = null;
        if (string.Equals(provider, "hiorg", StringComparison.Ordinal))
        {
            foundUser = await userQuery
                .AsSplitQuery()
                .FirstOrDefaultAsync(x => x.AuthProvider == provider && x.AuthProviderUserId == subjectGuid,
                    cancellationToken: httpContext.RequestAborted);
        }
        else if (userIdIsValidGuid)
        {
            foundUser = await userQuery
                .AsSplitQuery()
                .FirstOrDefaultAsync(x => x.Id == userId,
                    cancellationToken: httpContext.RequestAborted);
        }

        if (foundUser is null)
        {
            return new(ErrorCodes.NotFound);
        }

        return new Result<UserEntity, ErrorCodes>(foundUser);
    }

    public static Guid GetLoggedInUserId(this HttpContext httpContext, ApplicationDbContext dbContext)
    {
        var subjectGuid = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)
            ?.Value;

        if (subjectGuid is null)
        {
            return Guid.Empty;
        }

        var configuration = httpContext.RequestServices?.GetRequiredService<IConfiguration>() ?? new ConfigurationBuilder().Build();
        var provider = configuration["AuthProviderId"]?.Trim().ToLowerInvariant();
        if (string.Equals(provider, "hiorg", StringComparison.Ordinal))
        {           
            var mappedUser = dbContext.UserEntities
                .AsNoTracking()
                .FirstOrDefault(x => x.AuthProvider == provider && x.AuthProviderUserId == subjectGuid);

            if (mappedUser is null)
            {
                return Guid.Empty;
            }

            return mappedUser.Id;
        }

        var userIdIsValidGuid = Guid.TryParse(subjectGuid, out var userId);
        if (userIdIsValidGuid)
        {

            return userId;
        }

        return Guid.Empty;
    }

    public enum ErrorCodes
    {
        NotFound,
        Unauthorized,
        ClaimMissing,
        InvalidClaim
    }
}
