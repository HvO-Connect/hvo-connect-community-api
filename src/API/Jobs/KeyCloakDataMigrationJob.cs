using System.Globalization;
using API.Data;
using FS.Keycloak.RestApiClient.Api;
using FS.Keycloak.RestApiClient.Authentication.Client;
using FS.Keycloak.RestApiClient.ClientFactory;
using FS.Keycloak.RestApiClient.Model;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace API.Jobs;
[DisallowConcurrentExecution]
public class KeyCloakDataMigrationJob : IJob
{
    private readonly ILogger<KeyCloakDataMigrationJob> _logger;
    private readonly ApplicationDbContext _dbContext;
    private readonly IConfiguration _configuration;
    private readonly AuthenticationHttpClient _authenticationHttpClient;

    public KeyCloakDataMigrationJob(ILogger<KeyCloakDataMigrationJob> logger, ApplicationDbContext dbContext,
        IConfiguration configuration, AuthenticationHttpClient authenticationHttpClient)
    {
        _logger = logger;
        _dbContext = dbContext;
        _configuration = configuration;
        _authenticationHttpClient = authenticationHttpClient;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting MigrateUsersJob");

        var authority = _configuration["Authority"];
        var realm = authority?[(authority.IndexOf("/realms/", StringComparison.Ordinal) + 8)..^1];

        var usersApi = ApiClientFactory.Create<UsersApi>(_authenticationHttpClient);
        var roleMapperApi = ApiClientFactory.Create<RoleMapperApi>(_authenticationHttpClient);

        var users = await FetchAllUsersAsync(usersApi, realm, _logger, cancellationToken);

        var usersWithRoles = new List<Tuple<UserRepresentation, MappingsRepresentation>>();
        usersWithRoles.EnsureCapacity(users.Count);

        foreach (var user in users)
        {
            var roleMappingData = await ExecuteWithRetryAsync(
                () => roleMapperApi.GetUsersRoleMappingsByUserIdAsync(realm, user.Id, cancellationToken),
                "role mappings for user " + user.Id,
                _logger,
                cancellationToken);
            usersWithRoles.Add(new Tuple<UserRepresentation, MappingsRepresentation>(user, roleMappingData));
        }

        var groupEntities = new List<GroupEntity>();
        var userEntities = new List<UserEntity>();

        // One after the other, because the lists are not thread-safe.
        foreach (var tuple in usersWithRoles)
        {
            var (user, role) = tuple;

            var userEntity = new UserEntity
            {
                Id = new Guid(user.Id),
                FirstName = user.FirstName,
                LastName = user.LastName,
                Email = user.Email,
                Name = user.Username,
                AuthProvider = "keycloak",
                AuthProviderUserId = user.Id,
            };
            userEntities.Add(userEntity);

            // Keycloak sends null if a user has no realm role.
            foreach (var roleRepresentation in role?.RealmMappings ?? Enumerable.Empty<RoleRepresentation>())
            {
                if (groupEntities.Exists(x => x.Id == new Guid(roleRepresentation.Id)))
                    continue;
                var groupEntity = new GroupEntity
                {
                    Id = new Guid(roleRepresentation.Id),
                    Name = roleRepresentation.Name,
                    AuthProvider = "keycloak",
                    AuthProviderUserId = roleRepresentation.Id,
                };
                groupEntity.Members.Add(userEntity);
                groupEntities.Add(groupEntity);
            }
        }

        groupEntities = groupEntities.DistinctBy(x => x.AuthProviderUserId).ToList();
        userEntities = userEntities.DistinctBy(x => x.AuthProviderUserId).ToList();

        var toBeUpdatedGroupEntities = new List<GroupEntity>();
        foreach (var groupEntity in groupEntities.ToList())
        {
            var entity = await _dbContext.GroupEntities.AsNoTracking().Include(groupEntity => groupEntity.Members)
                .AsSplitQuery().SingleOrDefaultAsync(x => x.Id == groupEntity.Id,
                    cancellationToken: cancellationToken);

            if (entity == null)
            {
                continue;
            }

            groupEntities.Remove(groupEntity);
            groupEntity.CreatedAt = entity.CreatedAt;
            groupEntity.UpdatedAt = entity.UpdatedAt;


            if (GroupEntityEquals(entity, groupEntity))
            {
                continue;
            }

            entity = groupEntity;

            toBeUpdatedGroupEntities.Add(entity);
        }

        var toBeUpdatedUserEntities = new List<UserEntity>();
        foreach (var userEntity in userEntities.ToList())
        {
            // Also finds users who were marked as removed. Otherwise a returning user would be created a second time.
            var entity = await _dbContext.UserEntities.AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == userEntity.Id,
                cancellationToken: cancellationToken);

            if (entity == null)
            {
                continue;
            }

            userEntities.Remove(userEntity);
            userEntity.CreatedAt = entity.CreatedAt;
            userEntity.UpdatedAt = entity.UpdatedAt;
            // IsNotListedInAuthProviderAnymore is not copied, because the user is in Keycloak again.

            if (UserEntityEquals(entity, userEntity))
            {
                continue;
            }

            entity = userEntity;

            toBeUpdatedUserEntities.Add(entity);
        }

        await FlagUsersMissingFromKeycloakAsync(usersWithRoles, cancellationToken);

        _logger.LogInformation("A total of {Count} users and {Count2} groups need to be added", userEntities.Count,
            groupEntities.Count);
        _logger.LogInformation("A total of {Count} users and {Count2} groups need to be updated",
            toBeUpdatedUserEntities.Count, toBeUpdatedGroupEntities.Count);

        switch (userEntities.Count)
        {
            case 0 when toBeUpdatedUserEntities.Count == 0:
                return;
            // Users first, because the groups refer to them.
            case > 0:
                await _dbContext.UserEntities.AddRangeAsync(userEntities, cancellationToken);
                var defaultAppRole= await _dbContext.ApplicationRoles.SingleOrDefaultAsync(x => x.Name == "Default_ApplicationRole",
                    cancellationToken: cancellationToken);
                if (defaultAppRole == null)
                    break;
                foreach (var userEntity in userEntities)
                    defaultAppRole.RoleUserMembers.Add(userEntity);
                break;
        }

        if (toBeUpdatedUserEntities.Count > 0)
            _dbContext.UserEntities.UpdateRange(toBeUpdatedUserEntities);
        await _dbContext.SaveChangesAsync(cancellationToken);


        switch (groupEntities.Count)
        {
            case 0 when toBeUpdatedGroupEntities.Count == 0:
                return;
            case > 0:
                await _dbContext.GroupEntities.AddRangeAsync(groupEntities, cancellationToken);
                break;
        }

        if (toBeUpdatedGroupEntities.Count > 0)
            _dbContext.GroupEntities.UpdateRange(toBeUpdatedGroupEntities);


        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Completing MigrateUsersJob");
    }

    // Loads all pages. Keycloak only returns 100 users by default, and all others would be marked as removed.
    private static async Task<List<UserRepresentation>> FetchAllUsersAsync(
        UsersApi usersApi,
        string realm,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        const int pageSize = 100;
        var allUsers = new List<UserRepresentation>();
        var first = 0;

        while (true)
        {
            var page = await ExecuteWithRetryAsync(
                () => usersApi.GetUsersAsync(
                    realm,
                    briefRepresentation: true,
                    first: first,
                    max: pageSize,
                    cancellationToken: cancellationToken),
                "user list page starting at " + first.ToString(CultureInfo.InvariantCulture),
                logger,
                cancellationToken);

            allUsers.AddRange(page);

            if (page.Count < pageSize)
            {
                break;
            }

            first += pageSize;
        }

        return allUsers;
    }

    // Tries again with longer pauses, because Keycloak can answer with errors while it starts. After the last
    // attempt, the job waits for its next run.
    private static async Task<T> ExecuteWithRetryAsync<T>(
        Func<Task<T>> action,
        string operationDescription,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        const int maxAttempts = 6;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                return await action().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (attempt == maxAttempts)
                {
                    logger.LogError(ex,
                        "Keycloak call ({Operation}) failed after {MaxAttempts} attempts.",
                        operationDescription, maxAttempts);
                    throw;
                }

                var delay = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt - 1) * 5, 60));
                logger.LogWarning(ex,
                    "Keycloak call ({Operation}) failed (attempt {Attempt}/{MaxAttempts}). Retrying in {Delay}...",
                    operationDescription, attempt, maxAttempts, delay);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new InvalidOperationException("Unreachable");
    }

    // Marks users who are no longer in Keycloak. They are hidden, not deleted.
    internal async Task FlagUsersMissingFromKeycloakAsync(
        List<Tuple<UserRepresentation, MappingsRepresentation>> usersWithRoles,
        CancellationToken cancellationToken)
    {
        // An empty list is most likely an error, so nobody is marked.
        if (usersWithRoles.Count == 0)
        {
            _logger.LogWarning(
                "Keycloak returned an empty user list - skipping the flag reconciliation as a safety measure.");
            return;
        }

        // The tracker must be cleared at the end. Otherwise the later update fails, because the same users are
        // already tracked.
        try
        {
            var currentKeycloakUserIds = usersWithRoles
                .Select(tuple => new Guid(tuple.Item1.Id))
                .ToHashSet();

            var localKeycloakUsers = await _dbContext.UserEntities
                .IgnoreQueryFilters()
                .Where(x => x.AuthProvider == "keycloak")
                .ToListAsync(cancellationToken);

            var usersToFlag = localKeycloakUsers
                .Where(x => !x.IsNotListedInAuthProviderAnymore && !currentKeycloakUserIds.Contains(x.Id))
                .ToList();

            if (usersToFlag.Count == 0)
            {
                return;
            }

            foreach (var user in usersToFlag)
            {
                user.IsNotListedInAuthProviderAnymore = true;
            }

            _logger.LogInformation(
                "A total of {Count} local users are no longer present at Keycloak and will be flagged",
                usersToFlag.Count);

            // Removed users no longer need the key of the web app. If a user returns, a new key is created.
            var flaggedUserIds = usersToFlag.Select(x => x.Id).ToList();
            _dbContext.WebStorageKeys.RemoveRange(await _dbContext.WebStorageKeys
                .Where(x => flaggedUserIds.Contains(x.UserId))
                .ToListAsync(cancellationToken));

            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            _dbContext.ChangeTracker.Clear();
        }
    }

    private static bool UserEntityEquals(UserEntity entity1, UserEntity entity2)
    {
        return string.Equals(entity1.Email, entity2.Email, StringComparison.Ordinal)
               && string.Equals(entity1.FirstName, entity2.FirstName, StringComparison.Ordinal)
               && string.Equals(entity1.LastName, entity2.LastName
                   , StringComparison.Ordinal)
               && string.Equals(entity1.Name, entity2.Name, StringComparison.Ordinal)
               && entity1.Id == entity2.Id
               && entity1.IsNotListedInAuthProviderAnymore == entity2.IsNotListedInAuthProviderAnymore
               && string.Equals(entity1.AuthProviderUserId, entity2.AuthProviderUserId
                   , StringComparison.Ordinal)
               && string.Equals(entity1.AuthProvider, entity2.AuthProvider,
                   StringComparison.Ordinal);
    }

    private static bool GroupEntityEquals(GroupEntity entity1, GroupEntity entity2)
    {
        return string.Equals(entity1.Name, entity2.Name, StringComparison.Ordinal)
               && entity1.Id == entity2.Id
               && string.Equals(entity1.AuthProviderUserId, entity2.AuthProviderUserId
                   , StringComparison.Ordinal)
               && string.Equals(entity1.AuthProvider, entity2.AuthProvider,
                   StringComparison.Ordinal)
               && entity1.Members.OrderBy(x => x.Id).SequenceEqual(entity2.Members.OrderBy(x => x.Id));
    }
}
