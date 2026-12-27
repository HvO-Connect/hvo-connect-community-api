using System.Security.Claims;
using System.Text.Json;
using API.Controllers;
using API.Data;
using HVO.Domain;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Minio;
using Moq;
using OpenSearch.Client;

namespace API.Tests.StatisticTests;

// Setup and mocks for all statistic tests
public abstract class StatisticControllerTestBase : IDisposable
{
    protected readonly Mock<IOpenSearchClient> MockOsClient;
    protected readonly ApplicationDbContext DbContext;
    protected readonly StatisticController Controller;
    private static readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

    protected StatisticControllerTestBase()
    {
        var mockLogger = new Mock<ILogger<StatisticController>>();
        MockOsClient = new Mock<IOpenSearchClient>();
        var mockMinioClient = new Mock<IMinioClient>();
        var mockMediator = new Mock<IMediator>();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        DbContext = new ApplicationDbContext(options);

        Controller = new StatisticController(
            mockLogger.Object,
            MockOsClient.Object,
            DbContext,
            mockMinioClient.Object,
            mockMediator.Object
        );
    }

    public void Dispose()
    {
        DbContext.Dispose();
        GC.SuppressFinalize(this);
    }

    #region Helper Methods

    protected static JsonElement ToJsonElement(object? obj)
    {
        var json = JsonSerializer.Serialize(obj, _jsonOptions);
        return JsonDocument.Parse(json).RootElement;
    }

    // Creates a user with ReadStatistics and returns the ids of the user and the group.
    protected async Task<(Guid userId, Guid groupId)> SetupAuthenticatedUserWithPermissions(bool includeReadStatistics = true, bool includeReadChildGroupStatistics = false)
    {
        var userId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var roleId = Guid.NewGuid();

        var testUser = new UserEntity
        {
            Id = userId,
            AuthProviderUserId = userId.ToString(),
            AuthProvider = "test",
            Name = "Test User",
            Email = "test@example.com",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            OwnedGroups = new List<Group>(),
            AppRoles = new List<ApplicationRole>(),
            GroupRoles = new List<GroupRole>(),
            MemberOfGroupEntities = new List<GroupEntity>()
        };

        var permissions = new List<GroupPermission>();
        if (includeReadStatistics)
        {
            permissions.Add(new GroupPermission
            {
                Id = Guid.NewGuid(),
                Identifier = "read_statistics",
                OwnerRoleId = roleId
            });
        }
        if (includeReadChildGroupStatistics)
        {
            permissions.Add(new GroupPermission
            {
                Id = Guid.NewGuid(),
                Identifier = "read_child_group_statistics",
                OwnerRoleId = roleId
            });
        }

        var testGroup = new Group
        {
            Id = groupId,
            Name = "Test Group",
            Roles = new List<GroupRole>(),
            UserMembers = new List<UserEntity>(),
            GroupEntityMembers = new List<GroupEntity>(),
            UserOwnerId = userId,
            UserEntityOwner = testUser
        };

        var testRole = new GroupRole
        {
            Id = roleId,
            Name = "Test Role",
            GroupId = groupId,
            Group = testGroup,
            Permissions = permissions,
            RoleUserMembers = new List<UserEntity>(),
            RoleGroupMembers = new List<GroupEntity>()
        };

        foreach (var p in permissions)
        {
            p.OwnerRole = testRole;
        }
        testGroup.Roles = new List<GroupRole> { testRole };
        testUser.OwnedGroups = new List<Group> { testGroup };
        testUser.GroupRoles = new List<GroupRole> { testRole };

        await DbContext.UserEntities.AddAsync(testUser);
        await DbContext.Groups.AddAsync(testGroup);
        await DbContext.SaveChangesAsync();

        SetupControllerContext(userId);

        return (userId, groupId);
    }

    // Creates a user without ReadStatistics.
    protected async Task<Guid> SetupAuthenticatedUserWithoutPermissions()
    {
        var userId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var roleId = Guid.NewGuid();

        var testUser = new UserEntity
        {
            Id = userId,
            AuthProviderUserId = userId.ToString(),
            AuthProvider = "test",
            Name = "Test User Without Permissions",
            Email = "noperm@example.com",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            OwnedGroups = new List<Group>(),
            AppRoles = new List<ApplicationRole>(),
            GroupRoles = new List<GroupRole>(),
            MemberOfGroupEntities = new List<GroupEntity>()
        };

        var testGroup = new Group
        {
            Id = groupId,
            Name = "Test Group No Perm",
            Roles = new List<GroupRole>(),
            UserMembers = new List<UserEntity>(),
            GroupEntityMembers = new List<GroupEntity>(),
            UserOwnerId = userId,
            UserEntityOwner = testUser
        };

        var testRole = new GroupRole
        {
            Id = roleId,
            Name = "Limited Role",
            GroupId = groupId,
            Group = testGroup,
            Permissions = new List<GroupPermission>(),
            RoleUserMembers = new List<UserEntity>(),
            RoleGroupMembers = new List<GroupEntity>()
        };

        testGroup.Roles = new List<GroupRole> { testRole };
        testUser.OwnedGroups = new List<Group> { testGroup };
        testUser.GroupRoles = new List<GroupRole> { testRole };

        await DbContext.UserEntities.AddAsync(testUser);
        await DbContext.Groups.AddAsync(testGroup);
        await DbContext.SaveChangesAsync();

        SetupControllerContext(userId);

        return userId;
    }

    private void SetupControllerContext(Guid userId)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new("sub", userId.ToString())
        };
        var identity = new ClaimsIdentity(claims, "Test");
        var principal = new ClaimsPrincipal(identity);
        var httpContext = new DefaultHttpContext { User = principal };
        Controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
    }

    protected static ProtocolOwner CreateMockProtocolOwner(
        string templateId,
        string groupId,
        DateTime date,
        string? fieldId = null,
        List<string?>? fieldValues = null,
        bool markAsDraft = false)
    {
        var elements = new List<FilledElements>();

        if (fieldId != null)
        {
            elements.Add(new FilledElements
            {
                ID = fieldId,
                Value = fieldValues ?? []
            });
        }

        return new ProtocolOwner
        {
            Id = Guid.NewGuid().ToString(),
            userID = Guid.NewGuid().ToString(),
            groupID = new List<string> { groupId },
            ProtocolModel = new ProtocolModel
            {
                Id = templateId,
                date = date,
                State = ProtocolState.NotApproved,
                markAsDraft = markAsDraft,
                NameFieldOfProtocol = ["Test Protocol"],
                Schema =
                [
                    new FilledSchema { Name = "Test Schema", Elements = elements }
                ]
            }
        };
    }

    protected void SetupMockSearchResponse(List<ProtocolOwner> protocols)
    {
        var mockSearchResponse = new Mock<ISearchResponse<ProtocolOwner>>();
        mockSearchResponse.SetupGet(r => r.IsValid).Returns(true);
        mockSearchResponse.SetupGet(r => r.Documents).Returns(protocols);

        MockOsClient.Setup(c => c.SearchAsync(
            It.IsAny<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(),
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockSearchResponse.Object);
    }

    protected void SetupMockSearchResponseInvalid()
    {
        var mockSearchResponse = new Mock<ISearchResponse<ProtocolOwner>>();
        mockSearchResponse.SetupGet(r => r.IsValid).Returns(false);
        mockSearchResponse.SetupGet(r => r.Documents).Returns(new List<ProtocolOwner>());

        MockOsClient.Setup(c => c.SearchAsync(
            It.IsAny<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(),
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockSearchResponse.Object);
    }

    protected void SetupMockCountResponse(long _ = 0)
    {
        var mockCountResponse = new Mock<CountResponse>();
        mockCountResponse.SetupGet(r => r.IsValid).Returns(true);
        // Count can't be mocked, but IsValid is enough.

        MockOsClient.Setup(c => c.CountAsync(
            It.IsAny<Func<CountDescriptor<ProtocolOwner>, ICountRequest>>(),
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockCountResponse.Object);
    }

    #endregion
}

