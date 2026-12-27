using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using API.Data;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace API.Jobs;

[DisallowConcurrentExecution]
public class HiOrgDataMigrationJob : IJob
{
    private readonly ILogger<HiOrgDataMigrationJob> _logger;
    private readonly ApplicationDbContext _dbContext;
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;

    public HiOrgDataMigrationJob(
        ILogger<HiOrgDataMigrationJob> logger,
        ApplicationDbContext dbContext,
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory)
    {
        _logger = logger;
        _dbContext = dbContext;
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting HiOrgDataMigrationJob");

        var personalUrl = _configuration["AuthProviders:HiOrg:PersonalApiUrl"];
        if (string.IsNullOrWhiteSpace(personalUrl))
        {
            _logger.LogWarning("HiOrg personal API url is missing. Set AuthProviders:HiOrg:PersonalApiUrl.");
            return;
        }

        var token = await GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("HiOrg access token could not be resolved.");
            return;
        }

        var mappedUsers = await FetchUsersAsync(personalUrl, token, cancellationToken)
            .ConfigureAwait(false);
        if (mappedUsers is null)
        {
            _logger.LogInformation("HiOrg personal API returned 401. Refreshing token and retrying once.");
            var refreshedToken = await ForceRefreshAccessTokenAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(refreshedToken))
            {
                _logger.LogWarning("HiOrg token refresh after 401 failed.");
                return;
            }

            mappedUsers = await FetchUsersAsync(personalUrl, refreshedToken, cancellationToken)
                .ConfigureAwait(false);
            if (mappedUsers is null)
            {
                _logger.LogWarning("HiOrg personal API still returned 401 after refresh retry.");
                return;
            }
        }

        if (mappedUsers.Count == 0)
        {
            return;
        }

        await UpsertUsersAsync(mappedUsers, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("Completing HiOrgDataMigrationJob");
    }

    private async Task<List<HiOrgUserRecord>?> FetchUsersAsync(
        string personalUrl,
        string token,
        CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, personalUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("HiOrg personal API request failed. Status={StatusCode}", response.StatusCode);
            return new List<HiOrgUserRecord>();
        }

        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var elements = ExtractPeople(document.RootElement).ToList();
        if (elements.Count == 0)
        {
            _logger.LogWarning("HiOrg personal API returned no user entries.");
            return new List<HiOrgUserRecord>();
        }

        var mappedUsers = new List<HiOrgUserRecord>();
        foreach (var element in elements)
        {
            var record = MapUser(element);
            if (record is null)
            {
                _logger.LogWarning("Skipping HiOrg user entry without a usable id.");
                continue;
            }

            mappedUsers.Add(record);
        }

        if (mappedUsers.Count == 0)
        {
            _logger.LogWarning("No valid HiOrg user entries could be mapped.");
        }

        return mappedUsers;
    }

    private async Task<string?> ForceRefreshAccessTokenAsync(CancellationToken cancellationToken)
    {
        var providerId = _configuration["AuthProviderId"]?.Trim().ToLowerInvariant() ?? "hiorg";
        var tokenEntry = await _dbContext.AuthProviderTokens
            .SingleOrDefaultAsync(x => x.ProviderId == providerId, cancellationToken)
            .ConfigureAwait(false);

        if (tokenEntry is null || string.IsNullOrWhiteSpace(tokenEntry.RefreshToken))
        {
            return null;
        }

        return await RefreshAccessTokenAsync(tokenEntry, cancellationToken).ConfigureAwait(false);
    }

    private async Task UpsertUsersAsync(List<HiOrgUserRecord> mappedUsers, CancellationToken cancellationToken)
    {
        var authProvider = _configuration["AuthProviderId"]?.Trim().ToLowerInvariant() ?? "hiorg";
        var existingUsers = await LoadExistingUsersAsync(mappedUsers, authProvider, cancellationToken)
            .ConfigureAwait(false);
        var plan = BuildUpsertPlan(mappedUsers, existingUsers, authProvider);
        await SyncHiorgGroupVisibilitiesAsync(mappedUsers, cancellationToken).ConfigureAwait(false);
        await ApplyUpsertPlanAsync(plan, cancellationToken).ConfigureAwait(false);
        await FlagUsersMissingFromHiOrgAsync(mappedUsers, authProvider, cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<UserEntity>> LoadExistingUsersAsync(
        List<HiOrgUserRecord> mappedUsers,
        string authProvider,
        CancellationToken cancellationToken)
    {
        var uniqueIds = mappedUsers.Select(x => x.AuthProviderUserId)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // Also finds users who were marked as removed. Otherwise a returning user would be created a second time.
        return await _dbContext.UserEntities
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => x.AuthProvider == authProvider && uniqueIds.Contains(x.AuthProviderUserId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    // Marks users who are no longer in the HiOrg list. They are hidden, not deleted.
    internal async Task FlagUsersMissingFromHiOrgAsync(
        List<HiOrgUserRecord> mappedUsers,
        string authProvider,
        CancellationToken cancellationToken)
    {
        // An empty list is most likely an error, so nobody is marked.
        if (mappedUsers.Count == 0)
        {
            _logger.LogWarning(
                "HiOrg returned an empty user list - skipping the flag reconciliation as a safety measure.");
            return;
        }

        var currentProviderIds = mappedUsers
            .Select(x => x.AuthProviderUserId)
            .ToHashSet(StringComparer.Ordinal);

        var localUsers = await _dbContext.UserEntities
            .IgnoreQueryFilters()
            .Where(x => x.AuthProvider == authProvider)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var usersToFlag = localUsers
            .Where(x => !x.IsNotListedInAuthProviderAnymore && !currentProviderIds.Contains(x.AuthProviderUserId))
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
            "A total of {Count} local users are no longer present at HiOrg and will be flagged",
            usersToFlag.Count);

        // Removed users no longer need the key of the web app. If a user returns, a new key is created.
        var flaggedUserIds = usersToFlag.Select(x => x.Id).ToList();
        _dbContext.WebStorageKeys.RemoveRange(await _dbContext.WebStorageKeys
            .Where(x => flaggedUserIds.Contains(x.UserId))
            .ToListAsync(cancellationToken).ConfigureAwait(false));

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static UpsertPlan BuildUpsertPlan(
        List<HiOrgUserRecord> mappedUsers,
        List<UserEntity> existingUsers,
        string authProvider)
    {
        var existingByProviderId = existingUsers
            .ToDictionary(x => x.AuthProviderUserId, StringComparer.Ordinal);

        var toAdd = new List<UserEntity>();
        var toUpdate = new List<UserEntity>();

        foreach (var record in mappedUsers)
        {
            if (existingByProviderId.TryGetValue(record.AuthProviderUserId, out var existing))
            {
                var candidate = new UserEntity
                {
                    Id = existing.Id,
                    AuthProvider = authProvider,
                    AuthProviderUserId = record.AuthProviderUserId,
                    Email = record.Email,
                    FirstName = record.FirstName,
                    LastName = record.LastName,
                    Name = record.Name,
                    HiorgGroupNames = record.HiorgGroupNames,
                    HiOrgPermissions = record.HiOrgPermissions,
                    CreatedAt = existing.CreatedAt,
                    UpdatedAt = existing.UpdatedAt
                };

                if (!UserEntityEquals(existing, candidate))
                {
                    toUpdate.Add(candidate);
                }

                continue;
            }

            toAdd.Add(new UserEntity
            {
                Id = Guid.NewGuid(),
                AuthProvider = authProvider,
                AuthProviderUserId = record.AuthProviderUserId,
                Email = record.Email,
                FirstName = record.FirstName,
                LastName = record.LastName,
                Name = record.Name,
                HiorgGroupNames = record.HiorgGroupNames,
                HiOrgPermissions = record.HiOrgPermissions
            });
        }

        return new UpsertPlan(toAdd, toUpdate);
    }

    private async Task ApplyUpsertPlanAsync(UpsertPlan plan, CancellationToken cancellationToken)
    {
        _logger.LogInformation("HiOrg users to add: {AddCount}, to update: {UpdateCount}", plan.ToAdd.Count,
            plan.ToUpdate.Count);

        if (plan.ToAdd.Count > 0)
        {
            await _dbContext.UserEntities.AddRangeAsync(plan.ToAdd, cancellationToken).ConfigureAwait(false);
            var defaultAppRole = await _dbContext.ApplicationRoles
                .SingleOrDefaultAsync(x => x.Name == "Default_ApplicationRole", cancellationToken)
                .ConfigureAwait(false);
            if (defaultAppRole != null)
            {
                foreach (var user in plan.ToAdd)
                {
                    defaultAppRole.RoleUserMembers.Add(user);
                }
            }
        }

        if (plan.ToUpdate.Count > 0)
        {
            _dbContext.UserEntities.UpdateRange(plan.ToUpdate);
        }

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        var apiToken = _configuration["AuthProviders:HiOrg:ApiToken"];
        if (!string.IsNullOrWhiteSpace(apiToken))
        {
            return apiToken.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? apiToken["Bearer ".Length..].Trim()
                : apiToken.Trim();
        }

        var providerId = _configuration["AuthProviderId"]?.Trim().ToLowerInvariant() ?? "hiorg";
        var tokenEntry = await _dbContext.AuthProviderTokens
            .SingleOrDefaultAsync(x => x.ProviderId == providerId, cancellationToken)
            .ConfigureAwait(false);
        if (tokenEntry is null)
        {
            _logger.LogWarning("HiOrg refresh token not found. Connect once via login to seed it.");
            return null;
        }

        if (!string.IsNullOrWhiteSpace(tokenEntry.AccessToken) && tokenEntry.AccessTokenExpiresAt.HasValue)
        {
            if (tokenEntry.AccessTokenExpiresAt.Value > DateTimeOffset.UtcNow.AddMinutes(1))
            {
                return tokenEntry.AccessToken;
            }
        }

        if (string.IsNullOrWhiteSpace(tokenEntry.RefreshToken))
        {
            _logger.LogWarning("HiOrg refresh token is missing.");
            return null;
        }

        _logger.LogInformation("HiOrg access token expired/missing. Attempting refresh-token flow.");

        return await RefreshAccessTokenAsync(tokenEntry, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> RefreshAccessTokenAsync(AuthProviderToken tokenEntry, CancellationToken cancellationToken)
    {
        var tokenUrl = _configuration["AuthProviders:HiOrg:TokenUrl"];
        var clientId = _configuration["AuthProviders:HiOrg:ClientId"];
        var clientSecret = _configuration["AuthProviders:HiOrg:ClientSecret"];

        if (string.IsNullOrWhiteSpace(tokenUrl) || string.IsNullOrWhiteSpace(clientId) ||
            string.IsNullOrWhiteSpace(clientSecret))
        {
            _logger.LogWarning("HiOrg token refresh is missing required settings.");
            return null;
        }

        var request = BuildRefreshRequest(
            tokenUrl,
            clientId,
            clientSecret,
            tokenEntry.RefreshToken);
        using var response = await SendRefreshRequestAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("HiOrg token refresh failed. Status={StatusCode}", response.StatusCode);
            return null;
        }

        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        UpdateTokenEntryFromResponse(document.RootElement, tokenEntry);

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(tokenEntry.AccessToken))
        {
            _logger.LogWarning("HiOrg token refresh response did not contain access_token.");
        }

        return tokenEntry.AccessToken;
    }

    private static HttpRequestMessage BuildRefreshRequest(
        string tokenUrl,
        string clientId,
        string clientSecret,
        string? refreshToken)
    {
        var formValues = new List<KeyValuePair<string, string>>
        {
            new("grant_type", "refresh_token"),
            new("refresh_token", refreshToken ?? string.Empty),
            new("client_id", clientId),
            new("client_secret", clientSecret)
        };

        return new HttpRequestMessage(HttpMethod.Post, tokenUrl)
        {
            Content = new FormUrlEncodedContent(formValues)
        };
    }

    private async Task<HttpResponseMessage> SendRefreshRequestAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient();
        return await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static void UpdateTokenEntryFromResponse(JsonElement root, AuthProviderToken tokenEntry)
    {
        if (root.TryGetProperty("access_token", out var tokenElement) &&
            tokenElement.ValueKind == JsonValueKind.String)
        {
            tokenEntry.AccessToken = tokenElement.GetString();
        }

        if (root.TryGetProperty("refresh_token", out var refreshElement) &&
            refreshElement.ValueKind == JsonValueKind.String)
        {
            tokenEntry.RefreshToken = refreshElement.GetString();
        }

        if (root.TryGetProperty("expires_in", out var exp))
        {
            int? secs = exp.ValueKind switch
            {
                JsonValueKind.Number when exp.TryGetInt32(out var n) => n,
                JsonValueKind.String when int.TryParse(exp.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) => s,
                _ => null
            };

            if (secs is > 0)
                tokenEntry.AccessTokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(secs.Value - 60);
        }
    }

    private static IEnumerable<JsonElement> ExtractPeople(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            return root.EnumerateArray();
        }

        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                return data.EnumerateArray();
            }
            if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                return items.EnumerateArray();
            }
        }

        return Enumerable.Empty<JsonElement>();
    }

    private static HiOrgUserRecord? MapUser(JsonElement element)
    {
        var attributes = GetAttributesElement(element);
        var id = GetString(element, attributes, "id", "personalId", "personId", "personID", "userId", "userID");
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var firstName = GetString(element, attributes, "firstName", "firstname", "first_name", "vorname");
        var lastName = GetString(element, attributes, "lastName", "lastname", "last_name", "nachname");
        var email = GetString(element, attributes, "email", "mail", "eMail");
        var name = GetString(element, attributes, "username", "userName", "name", "displayName");

        if (string.IsNullOrWhiteSpace(name))
        {
            name = string.Join(" ", new[] { firstName, lastName }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            name = email ?? id;
        }

        var groupNames = GetGroupNames(attributes, element);
        var permissions = GetPermissions(attributes, element);

        return new HiOrgUserRecord(id, firstName, lastName, email, name, groupNames, permissions);
    }

    private static List<string> GetGroupNames(JsonElement? attributes, JsonElement element)
    {
        if (TryGetArray(attributes, element, "gruppen_namen", out var groupsElement))
        {
            var rawNames = new List<string>();
            AppendGroupNames(groupsElement, rawNames);
            return NormalizeGroupNames(rawNames);
        }

        return new List<string>();
    }

    private static void AppendGroupNames(JsonElement element, List<string> names)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var name = element.GetString();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }

                break;
            case JsonValueKind.Array:
                foreach (var child in element.EnumerateArray())
                {
                    AppendGroupNames(child, names);
                }

                break;
        }
    }

    private static List<string> NormalizeGroupNames(IEnumerable<string> names)
    {
        return names
            .Select(name => name.Trim())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<string> GetPermissions(JsonElement? attributes, JsonElement element)
    {
        if (TryGetArray(attributes, element, "rechte", out var permissionsElement))
        {
            var rawPermissions = new List<string>();
            AppendPermissions(permissionsElement, rawPermissions);
            return NormalizePermissions(rawPermissions);
        }

        return new List<string>();
    }

    private static void AppendPermissions(JsonElement element, List<string> permissions)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var permission = element.GetString();
                if (!string.IsNullOrWhiteSpace(permission))
                {
                    permissions.Add(permission);
                }

                break;
            case JsonValueKind.Array:
                foreach (var child in element.EnumerateArray())
                {
                    AppendPermissions(child, permissions);
                }

                break;
        }
    }

    private static List<string> NormalizePermissions(IEnumerable<string> permissions)
    {
        return permissions
            .Select(permission => permission.Trim().ToLowerInvariant())
            .Where(permission => !string.IsNullOrWhiteSpace(permission))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(permission => permission, StringComparer.Ordinal)
            .ToList();
    }

    private static JsonElement? GetAttributesElement(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty("attributes", out var attributes))
        {
            return attributes;
        }

        return null;
    }

    private static string? GetString(JsonElement element, JsonElement? attributes, params string[] names)
    {
        foreach (var name in names)
        {
            if (attributes.HasValue && attributes.Value.TryGetProperty(name, out var attributeValue) &&
                attributeValue.ValueKind == JsonValueKind.String)
            {
                return attributeValue.GetString();
            }

            if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
        }

        return null;
    }

    private static bool TryGetArray(
        JsonElement? attributes,
        JsonElement element,
        string name,
        out JsonElement arrayElement)
    {
        if (attributes.HasValue && attributes.Value.TryGetProperty(name, out arrayElement) &&
            arrayElement.ValueKind == JsonValueKind.Array)
        {
            return true;
        }

        if (element.TryGetProperty(name, out arrayElement) && arrayElement.ValueKind == JsonValueKind.Array)
        {
            return true;
        }

        arrayElement = default;
        return false;
    }

    private async Task SyncHiorgGroupVisibilitiesAsync(
        IEnumerable<HiOrgUserRecord> mappedUsers,
        CancellationToken cancellationToken)
    {
        var allGroupNames = mappedUsers
            .SelectMany(user => user.HiorgGroupNames)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (allGroupNames.Count == 0)
        {
            return;
        }

        var existing = await _dbContext.HiorgGroupVisibilities
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var existingByName = new HashSet<string>(existing.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);

        foreach (var name in allGroupNames)
        {
            if (existingByName.Contains(name))
            {
                continue;
            }

            _dbContext.HiorgGroupVisibilities.Add(new HiorgGroupVisibility
            {
                Id = Guid.NewGuid(),
                Name = name,
                CannotSeeOtherGroups = false,
                CannotSeeOtherGroupsEvenWithAdvancedPermissions = false
            });
        }
    }

    private static bool UserEntityEquals(UserEntity existing, UserEntity candidate)
    {
        return string.Equals(existing.Email, candidate.Email, StringComparison.Ordinal)
               && string.Equals(existing.FirstName, candidate.FirstName, StringComparison.Ordinal)
               && string.Equals(existing.LastName, candidate.LastName, StringComparison.Ordinal)
               && string.Equals(existing.Name, candidate.Name, StringComparison.Ordinal)
               && string.Equals(existing.AuthProviderUserId, candidate.AuthProviderUserId, StringComparison.Ordinal)
               && string.Equals(existing.AuthProvider, candidate.AuthProvider, StringComparison.Ordinal)
               && existing.Id == candidate.Id
               && existing.IsNotListedInAuthProviderAnymore == candidate.IsNotListedInAuthProviderAnymore
               && GroupNamesEqual(existing.HiorgGroupNames, candidate.HiorgGroupNames)
               && PermissionsEqual(existing.HiOrgPermissions, candidate.HiOrgPermissions);
    }

    private static bool GroupNamesEqual(IReadOnlyCollection<string>? left, IReadOnlyCollection<string>? right)
    {
        if (left is null || left.Count == 0)
        {
            return right is null || right.Count == 0;
        }

        if (right is null || left.Count != right.Count)
        {
            return false;
        }

        return left.SequenceEqual(right, StringComparer.OrdinalIgnoreCase);
    }

    private static bool PermissionsEqual(IReadOnlyCollection<string>? left, IReadOnlyCollection<string>? right)
    {
        if (left is null || left.Count == 0)
        {
            return right is null || right.Count == 0;
        }

        if (right is null || left.Count != right.Count)
        {
            return false;
        }

        return left.SequenceEqual(right, StringComparer.Ordinal);
    }

    // Internal for the tests
    internal sealed record HiOrgUserRecord(
        string AuthProviderUserId,
        string? FirstName,
        string? LastName,
        string? Email,
        string Name,
        List<string> HiorgGroupNames,
        List<string> HiOrgPermissions);

    private sealed record UpsertPlan(List<UserEntity> ToAdd, List<UserEntity> ToUpdate);
}
