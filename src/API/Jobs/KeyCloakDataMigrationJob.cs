using API.Data;
using FS.Keycloak.RestApiClient.Api;
using FS.Keycloak.RestApiClient.Authentication.Client;
using FS.Keycloak.RestApiClient.ClientFactory;
using FS.Keycloak.RestApiClient.Model;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace API.Jobs;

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

    public async Task Execute(IJobExecutionContext context)
    {
        _logger.LogInformation("Starting MigrateUsersJob");

        var authority = _configuration["Authority"];
        var realm = authority?[(authority.IndexOf("/realms/", StringComparison.Ordinal) + 8)..^1];

        var usersApi = ApiClientFactory.Create<UsersApi>(_authenticationHttpClient);
        var roleMapperApi = ApiClientFactory.Create<RoleMapperApi>(_authenticationHttpClient);

        var users = await usersApi.GetUsersAsync(realm, briefRepresentation: true,
            cancellationToken: context.CancellationToken);

        var usersWithRoles = new List<Tuple<UserRepresentation, MappingsRepresentation>>();
        usersWithRoles.EnsureCapacity(users.Count);

        foreach (var user in users)
        {
            var roleMappingData =
                await roleMapperApi.GetUsersRoleMappingsByUserIdAsync(realm, user.Id, context.CancellationToken);
            usersWithRoles.Add(new Tuple<UserRepresentation, MappingsRepresentation>(user, roleMappingData));
        }

        var groupEntities = new List<GroupEntity>();
        var userEntities = new List<UserEntity>();

        usersWithRoles.AsParallel().ForAll(tuple =>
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

            role.RealmMappings.AsParallel().ForAll(roleRepresentation =>
            {
                if (groupEntities.Exists(x => x.Id == new Guid(roleRepresentation.Id)))
                    return;
                var groupEntity = new GroupEntity
                {
                    Id = new Guid(roleRepresentation.Id),
                    Name = roleRepresentation.Name,
                    AuthProvider = "keycloak",
                    AuthProviderUserId = roleRepresentation.Id,
                };
                groupEntity.Members.Add(userEntity);
                groupEntities.Add(groupEntity);
            });
        });

        groupEntities = groupEntities.DistinctBy(x => x.AuthProviderUserId).ToList();
        userEntities = userEntities.DistinctBy(x => x.AuthProviderUserId).ToList();

        var toBeUpdatedGroupEntities = new List<GroupEntity>();
        foreach (var groupEntity in groupEntities.ToList())
        {
            var entity = await _dbContext.GroupEntities.AsNoTracking().Include(groupEntity => groupEntity.Members)
                .AsSplitQuery().SingleOrDefaultAsync(x => x.Id == groupEntity.Id,
                    cancellationToken: context.CancellationToken);

            if (entity == null)
            {
                continue;
            }

            groupEntities.Remove(groupEntity);
            // Values that are not allowed to be changed manually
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
            var entity = await _dbContext.UserEntities.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userEntity.Id,
                cancellationToken: context.CancellationToken);

            if (entity == null)
            {
                continue;
            }

            userEntities.Remove(userEntity);
            // Values that are not allowed to be changed manually
            userEntity.CreatedAt = entity.CreatedAt;
            userEntity.UpdatedAt = entity.UpdatedAt;

            if (UserEntityEquals(entity, userEntity))
            {
                continue;
            }

            entity = userEntity;

            toBeUpdatedUserEntities.Add(entity);
        }

        _logger.LogInformation("A total of {Count} users and {Count2} groups need to be added", userEntities.Count,
            groupEntities.Count);
        _logger.LogInformation("A total of {Count} users and {Count2} groups need to be updated",
            toBeUpdatedUserEntities.Count, toBeUpdatedGroupEntities.Count);

        switch (userEntities.Count)
        {
            case 0 when toBeUpdatedUserEntities.Count == 0:
                return;
            // Update UserEntities first, because they are referenced by GroupEntities
            case > 0:
                await _dbContext.UserEntities.AddRangeAsync(userEntities, context.CancellationToken);
                var defaultAppRole= await _dbContext.ApplicationRoles.SingleOrDefaultAsync(x => x.Name == "Default_ApplicationRole",
                    cancellationToken: context.CancellationToken);
                if (defaultAppRole == null)
                    break;
                foreach (var userEntity in userEntities)
                    defaultAppRole.RoleUserMembers.Add(userEntity);
                break;
        }

        if (toBeUpdatedUserEntities.Count > 0)
            _dbContext.UserEntities.UpdateRange(toBeUpdatedUserEntities);
        await _dbContext.SaveChangesAsync(context.CancellationToken);


        switch (groupEntities.Count)
        {
            case 0 when toBeUpdatedGroupEntities.Count == 0:
                return;
            case > 0:
                await _dbContext.GroupEntities.AddRangeAsync(groupEntities, context.CancellationToken);
                break;
        }

        if (toBeUpdatedGroupEntities.Count > 0)
            _dbContext.GroupEntities.UpdateRange(toBeUpdatedGroupEntities);


        await _dbContext.SaveChangesAsync(context.CancellationToken);

        _logger.LogInformation("Completing MigrateUsersJob");
    }

    private static bool UserEntityEquals(UserEntity entity1, UserEntity entity2)
    {
        return string.Equals(entity1.Email, entity2.Email, StringComparison.Ordinal)
               && string.Equals(entity1.FirstName, entity2.FirstName, StringComparison.Ordinal)
               && string.Equals(entity1.LastName, entity2.LastName
                   , StringComparison.Ordinal)
               && string.Equals(entity1.Name, entity2.Name, StringComparison.Ordinal)
               && entity1.Id == entity2.Id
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
