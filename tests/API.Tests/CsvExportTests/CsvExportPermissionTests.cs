using API.Controllers.CsvExport.Resolver;
using API.Data;
using HVO.Domain;
using HVO.Domain.Data;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using OpenSearch.Client;
using Xunit;

namespace API.Tests.CsvExportTests;

// Rights for the statistic export: own groups, subgroups and archived groups
public class CsvExportPermissionTests
{
    private static ApplicationDbContext CreateInMemoryDb() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static (UserEntity user, Group parent, Group child) SeedParentChildAndUser(
        ApplicationDbContext db,
        bool parentHasReadStatistics,
        bool parentHasReadChildGroupStatistics)
    {
        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var parentRole = new GroupRole
        {
            Id = Guid.NewGuid(),
            Name = "ParentRole",
            Group = parent,
            GroupId = parent.Id,
            Permissions = new List<GroupPermission>()
        };

        if (parentHasReadStatistics)
        {
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadStatistics));
        }

        if (parentHasReadChildGroupStatistics)
        {
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadChildGroupStatistics));
        }

        parent.Roles.Add(parentRole);

        var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };
        var childRole = new GroupRole
        {
            Id = Guid.NewGuid(),
            Name = "ChildRole",
            Group = child,
            GroupId = child.Id,
            Permissions = new List<GroupPermission>()
        };
        child.Roles.Add(childRole);

        var link = new GroupParentChildLink
        {
            ParentId = parent.Id,
            Parent = parent,
            ChildId = child.Id,
            Child = child,
            AllowedTemplateIdsToEvaluate = new List<string>(),
            AllowedTemplateIdsToView = new List<string>()
        };
        parent.Children = new List<GroupParentChildLink> { link };
        child.Parents = new List<GroupParentChildLink> { link };

        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "u1",
            Name = "Test User",
            OwnedGroups = new List<Group>(),
            AppRoles = Array.Empty<ApplicationRole>(),
            GroupRoles = new List<GroupRole> { parentRole }
        };
        parentRole.RoleUserMembers.Add(user);

        db.Groups.Add(parent);
        db.Groups.Add(child);
        db.GroupRoles.Add(parentRole);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.UserEntities.Add(user);
        db.SaveChanges();

        return (user, parent, child);
    }

    private static ProtocolOwner CreateProtocol(string templateId, string groupId, DateTime date) =>
        new()
        {
            Id = Guid.NewGuid().ToString(),
            userID = Guid.NewGuid().ToString(),
            groupID = new List<string> { groupId },
            ProtocolModel = new ProtocolModel
            {
                Id = templateId,
                version = 1,
                date = date,
                State = ProtocolState.Approved,
                Schema = new List<FilledSchema>()
            }
        };

    [Fact]
    public async Task ResolveAsync_ThrowsUnauthorizedAccessException_WhenUserHasNoReadStatisticsPermission()
    {
        using var db = CreateInMemoryDb();
        var (user, _, _) = SeedParentChildAndUser(db, parentHasReadStatistics: false, parentHasReadChildGroupStatistics: false);

        var osClient = Substitute.For<IOpenSearchClient>();
        CsvExportFixtures.SetupTemplateNameLookup(osClient, "tpl-1", "Test Vorlage");

        var resolver = new ProtocolResolver(osClient, db);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            resolver.ResolveAsync(
                user,
                "tpl-1",
                DateTimeOffset.UtcNow.AddDays(-2),
                DateTimeOffset.UtcNow,
                onlyOwnGroup: false,
                CancellationToken.None));
    }

    [Fact]
    public async Task ResolveAsync_OnlyOwnGroup_ExcludesChildGroupProtocols()
    {
        using var db = CreateInMemoryDb();
        var (user, parent, child) = SeedParentChildAndUser(db, parentHasReadStatistics: true, parentHasReadChildGroupStatistics: true);

        var osClient = Substitute.For<IOpenSearchClient>();
        CsvExportFixtures.SetupTemplateNameLookup(osClient, "tpl-1", "Test Vorlage");

        var protocolInParent = CreateProtocol("tpl-1", parent.Id.ToString(), DateTime.UtcNow.AddDays(-1));
        var protocolInChild = CreateProtocol("tpl-1", child.Id.ToString(), DateTime.UtcNow.AddDays(-1));

        var authorizedOwnGroupOnly = GroupAccessHelper.GetStatisticGroupIds(user, db, includeChildGroups: false)
            .Select(g => g.ToString());

        CsvExportFixtures.SetupProtocolSearch(osClient, authorizedOwnGroupOnly, protocolInParent, protocolInChild);

        var resolver = new ProtocolResolver(osClient, db);

        var buckets = await resolver.ResolveAsync(
            user,
            "tpl-1",
            DateTimeOffset.UtcNow.AddDays(-2),
            DateTimeOffset.UtcNow,
            onlyOwnGroup: true,
            CancellationToken.None);

        var bucket = Assert.Single(buckets);
        Assert.Equal(parent.Id, bucket.GroupId);
    }

    [Fact]
    public async Task ResolveAsync_WithHierarchy_IncludesChildGroupProtocols()
    {
        using var db = CreateInMemoryDb();
        var (user, parent, child) = SeedParentChildAndUser(db, parentHasReadStatistics: true, parentHasReadChildGroupStatistics: true);

        var osClient = Substitute.For<IOpenSearchClient>();
        CsvExportFixtures.SetupTemplateNameLookup(osClient, "tpl-1", "Test Vorlage");

        var protocolInParent = CreateProtocol("tpl-1", parent.Id.ToString(), DateTime.UtcNow.AddDays(-1));
        var protocolInChild = CreateProtocol("tpl-1", child.Id.ToString(), DateTime.UtcNow.AddDays(-1));

        var authorizedWithHierarchy = GroupAccessHelper.GetStatisticGroupIds(user, db, includeChildGroups: true)
            .Select(g => g.ToString());

        CsvExportFixtures.SetupProtocolSearch(osClient, authorizedWithHierarchy, protocolInParent, protocolInChild);

        var resolver = new ProtocolResolver(osClient, db);

        var buckets = await resolver.ResolveAsync(
            user,
            "tpl-1",
            DateTimeOffset.UtcNow.AddDays(-2),
            DateTimeOffset.UtcNow,
            onlyOwnGroup: false,
            CancellationToken.None);

        Assert.Equal(2, buckets.Count);
        Assert.Contains(buckets, b => b.GroupId == parent.Id);
        Assert.Contains(buckets, b => b.GroupId == child.Id);
    }

    [Fact]
    public async Task ResolveAsync_ParentReadStatisticsWithoutReadChildGroupStatistics_DoesNotCascadeToChild()
    {
        using var db = CreateInMemoryDb();
        var (user, parent, child) = SeedParentChildAndUser(db, parentHasReadStatistics: true, parentHasReadChildGroupStatistics: false);

        var osClient = Substitute.For<IOpenSearchClient>();
        CsvExportFixtures.SetupTemplateNameLookup(osClient, "tpl-1", "Test Vorlage");

        var protocolInChild = CreateProtocol("tpl-1", child.Id.ToString(), DateTime.UtcNow.AddDays(-1));

        var authorized = GroupAccessHelper.GetStatisticGroupIds(user, db, includeChildGroups: true)
            .Select(g => g.ToString());

        CsvExportFixtures.SetupProtocolSearch(osClient, authorized, protocolInChild);

        var resolver = new ProtocolResolver(osClient, db);

        var buckets = await resolver.ResolveAsync(
            user,
            "tpl-1",
            DateTimeOffset.UtcNow.AddDays(-2),
            DateTimeOffset.UtcNow,
            onlyOwnGroup: false,
            CancellationToken.None);

        // The parent group does not have ReadChildGroupStatistics.
        Assert.Empty(buckets);
    }

    [Fact]
    public async Task ResolveAsync_IncludesArchivedGroup_WhenUserIsDirectMember()
    {
        using var db = CreateInMemoryDb();

        var archivedGroup = new Group
        {
            Id = Guid.NewGuid(),
            Name = "Archivierte Gruppe",
            Roles = new List<GroupRole>(),
            IsArchived = true
        };
        var role = new GroupRole
        {
            Id = Guid.NewGuid(),
            Name = "Role",
            Group = archivedGroup,
            GroupId = archivedGroup.Id,
            Permissions = new List<GroupPermission> { new(PermissionIdentifiers.ReadStatistics) }
        };
        archivedGroup.Roles.Add(role);

        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "u2",
            Name = "Archived Group User",
            OwnedGroups = new List<Group>(),
            AppRoles = Array.Empty<ApplicationRole>(),
            GroupRoles = new List<GroupRole> { role }
        };
        role.RoleUserMembers.Add(user);

        db.Groups.Add(archivedGroup);
        db.GroupRoles.Add(role);
        db.UserEntities.Add(user);
        db.SaveChanges();

        var osClient = Substitute.For<IOpenSearchClient>();
        CsvExportFixtures.SetupTemplateNameLookup(osClient, "tpl-1", "Test Vorlage");

        var protocol = CreateProtocol("tpl-1", archivedGroup.Id.ToString(), DateTime.UtcNow.AddDays(-1));

        var authorized = GroupAccessHelper.GetStatisticGroupIds(user, db, includeChildGroups: false)
            .Select(g => g.ToString());

        CsvExportFixtures.SetupProtocolSearch(osClient, authorized, protocol);

        var resolver = new ProtocolResolver(osClient, db);

        var buckets = await resolver.ResolveAsync(
            user,
            "tpl-1",
            DateTimeOffset.UtcNow.AddDays(-2),
            DateTimeOffset.UtcNow,
            onlyOwnGroup: true,
            CancellationToken.None);

        var bucket = Assert.Single(buckets);
        Assert.Equal(archivedGroup.Id, bucket.GroupId);
    }

    [Fact]
    public async Task ResolveAsync_ReturnsEmptyList_WhenNoProtocolsMatchAuthorizedGroups()
    {
        using var db = CreateInMemoryDb();
        var (user, _, _) = SeedParentChildAndUser(db, parentHasReadStatistics: true, parentHasReadChildGroupStatistics: false);

        var osClient = Substitute.For<IOpenSearchClient>();
        CsvExportFixtures.SetupTemplateNameLookup(osClient, "tpl-1", "Test Vorlage");
        CsvExportFixtures.SetupProtocolSearch(osClient, Enumerable.Empty<string>());

        var resolver = new ProtocolResolver(osClient, db);

        var buckets = await resolver.ResolveAsync(
            user,
            "tpl-1",
            DateTimeOffset.UtcNow.AddDays(-2),
            DateTimeOffset.UtcNow,
            onlyOwnGroup: true,
            CancellationToken.None);

        Assert.Empty(buckets);
    }
}
