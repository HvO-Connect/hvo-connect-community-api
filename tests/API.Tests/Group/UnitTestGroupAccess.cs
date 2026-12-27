using System;
using System.Collections.Generic;
using System.Linq;
using API.Data;
using HVO.Domain.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace API.Tests.Protocol;

public class UnitTestGroupAccess
{
    private static ApplicationDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options);
    }

    private static (UserEntity user, Group parent, Group child, GroupParentChildLink link) SeedParentChildAndUser(ApplicationDbContext db, bool parentHasEditHierarchy, bool childIsArchived = false)
    {
        var parent = new Group
        {
            Id = Guid.NewGuid(),
            Name = "Parent",
            Roles = new List<GroupRole>()
        };

        var parentRole = new GroupRole
        {
            Id = Guid.NewGuid(),
            Name = "ParentRole",
            Group = parent,
            GroupId = parent.Id,
            Permissions = new List<GroupPermission>()
        };

        if (parentHasEditHierarchy)
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));

        parent.Roles.Add(parentRole);

        var child = new Group
        {
            Id = Guid.NewGuid(),
            Name = "Child",
            Roles = new List<GroupRole>(),
            IsArchived = childIsArchived
        };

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
            Name = "User One",
            FirstName = "User",
            LastName = "One",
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

        return (user, parent, child, link);
    }

    private static (UserEntity user, Group grandparent, Group parent, Group child) SeedThreeLevelHierarchy(ApplicationDbContext db,
        bool grantPermissionOnGrandparent = false,
        bool grantPermissionOnParent = false)
    {
        var grandparent = new Group { Id = Guid.NewGuid(), Name = "Grandparent", Roles = new List<GroupRole>() };
        var grandparentRole = new GroupRole { Id = Guid.NewGuid(), Name = "GrandparentRole", Group = grandparent, GroupId = grandparent.Id, Permissions = new List<GroupPermission>() };
        if (grantPermissionOnGrandparent)
        {
            grandparentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
        }
        grandparent.Roles.Add(grandparentRole);

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentRole", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
        if (grantPermissionOnParent)
        {
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
        }
        parent.Roles.Add(parentRole);

        var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildRole", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        child.Roles.Add(childRole);

        var link1 = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };
        var link2 = new GroupParentChildLink { ParentId = grandparent.Id, Parent = grandparent, ChildId = parent.Id, Child = parent, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };

        grandparent.Children = new List<GroupParentChildLink> { link2 };
        parent.Parents = new List<GroupParentChildLink> { link2 };
        parent.Children = new List<GroupParentChildLink> { link1 };
        child.Parents = new List<GroupParentChildLink> { link1 };

        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "u_hier",
            Name = "Hier User",
            FirstName = "Hier",
            LastName = "User",
            OwnedGroups = new List<Group>(),
            AppRoles = Array.Empty<ApplicationRole>(),
            GroupRoles = new List<GroupRole> { parentRole }
        };

        parentRole.RoleUserMembers.Add(user);

        db.Groups.AddRange(grandparent, parent, child);
        db.GroupRoles.AddRange(grandparentRole, parentRole, childRole);
        db.GroupParentChildLinks.AddRange(link1, link2);
        db.UserEntities.Add(user);
        db.SaveChanges();

        return (user, grandparent, parent, child);
    }

    [Fact]
    public void GetAuthorizedGroupIds_ShouldIncludeChild_WhenObserveParentsAndParentHasEditHierarchy()
    {
        using var db = CreateInMemoryDb();
        var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: true, childIsArchived: false);

        var result = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            observeParentsAndAdd: true
        );

        Assert.Contains(parent.Id, result);
        Assert.Contains(child.Id, result);
    }

    [Fact]
    public void GetAuthorizedGroupIds_ShouldNotIncludeChild_EvenWhenObserveParentsAndParentHasEditHierarchy()
    {
        using var db = CreateInMemoryDb();
        var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: true, childIsArchived: false);

        var result = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            observeParentsAndAdd: false
        );

        Assert.Contains(parent.Id, result);
        Assert.DoesNotContain(child.Id, result);
    }

    [Fact]
    public void GetAuthorizedGroupIds_ShouldRespectArchivedFlag_WhenChildIsArchived()
    {
        using var db = CreateInMemoryDb();
        var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: true, childIsArchived: true);

        var resultNoArchived = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            observeParentsAndAdd: true
        );

        Assert.Contains(parent.Id, resultNoArchived);
        Assert.DoesNotContain(child.Id, resultNoArchived);

        var resultWithArchived = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            includeArchivedGroups: true,
            observeParentsAndAdd: true
        );

        Assert.Contains(parent.Id, resultWithArchived);
        Assert.Contains(child.Id, resultWithArchived);
    }

    [Fact]
    public void GetAuthorizedGroupIds_ShouldRespectStandardAndRequiredPermissions()
    {
        using var db = CreateInMemoryDb();

        var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: false, childIsArchived: false);

        // EditHierarchy is missing.
        var resultNoStd = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            standardPermissions: new[] { PermissionIdentifiers.EditHierarchy }
        );

        Assert.DoesNotContain(parent.Id, resultNoStd);

        var parentRole = db.GroupRoles.First(gr => gr.GroupId == parent.Id);
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
        db.SaveChanges();

        var resultWithStd = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            standardPermissions: new[] { PermissionIdentifiers.EditHierarchy }
        );

        Assert.Contains(parent.Id, resultWithStd);

        // This right is missing.
        var resultMissingReq = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            standardPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            requiredGroupPermissions: new[] { PermissionIdentifiers.CreateGroup }
        );

        Assert.DoesNotContain(parent.Id, resultMissingReq);

        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.CreateGroup));
        db.SaveChanges();

        var resultWithReq = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            standardPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            requiredGroupPermissions: new[] { PermissionIdentifiers.CreateGroup }
        );

        Assert.Contains(parent.Id, resultWithReq);
    }

    [Fact]
    public void GetAuthorizedGroupIds_ShouldAllowWhenIncludeSelfMembershipIsTrue()
    {
        using var db = CreateInMemoryDb();

        // Only EditHierarchy, not CreateGroup
        var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: true, childIsArchived: false);

        var resultWithoutSelf = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            standardPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            requiredGroupPermissions: new[] { PermissionIdentifiers.CreateGroup }
        );

        Assert.DoesNotContain(parent.Id, resultWithoutSelf);

        var resultWithSelf = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            standardPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            requiredGroupPermissions: new[] { PermissionIdentifiers.CreateGroup },
            includeSelfMembership: true
        );

        Assert.Contains(parent.Id, resultWithSelf);
    }

    [Fact]
    public void GetAuthorizedGroupIds_IgnoreGroupMembership_WithApplicationPermission_ReturnsAllGroups()
    {
        using var db = CreateInMemoryDb();

        var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: false, childIsArchived: false);

        var appRole = new API.Data.ApplicationRole
        {
            Id = Guid.NewGuid(),
            Name = "AppRoleForTests",
            Permissions = new List<API.Data.ApplicationPermission> { new API.Data.ApplicationPermission(PermissionIdentifiers.CreateGroup) }
        };

        user.AppRoles = new List<API.Data.ApplicationRole> { appRole };

        var result = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            requiredGroupPermissions: new[] { PermissionIdentifiers.CreateGroup },
            ignoreGroupMembership: true
        );

        Assert.Contains(parent.Id, result);
        Assert.Contains(child.Id, result);
    }

    [Fact]
    public void GetAuthorizedGroupIds_WithApplicationPermission_ReturnsOnlyMemberGroups()
    {
        using var db = CreateInMemoryDb();

        var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: false, childIsArchived: false);

        var appRole = new API.Data.ApplicationRole
        {
            Id = Guid.NewGuid(),
            Name = "AppRoleForTests",
            Permissions = new List<API.Data.ApplicationPermission> { new API.Data.ApplicationPermission(PermissionIdentifiers.CreateGroup) }
        };

        user.AppRoles = new List<API.Data.ApplicationRole> { appRole };

        var result = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            requiredGroupPermissions: new[] { PermissionIdentifiers.CreateGroup }
        );

        Assert.Contains(parent.Id, result);
        Assert.DoesNotContain(child.Id, result);
    }

    [Fact]
    public void GetAuthorizedGroupIds_ObserveHierarchyAndAdd_ReturnsPathParents()
    {
        using var db = CreateInMemoryDb();

        var (user, grandparent, parent, child) = SeedThreeLevelHierarchy(db, grantPermissionOnGrandparent: false, grantPermissionOnParent: false);

        var appRole = new API.Data.ApplicationRole { Id = Guid.NewGuid(), Name = "AppEdit", Permissions = new List<API.Data.ApplicationPermission> { new API.Data.ApplicationPermission(PermissionIdentifiers.EditHierarchy) } };
        user.AppRoles = new List<API.Data.ApplicationRole> { appRole };

        var path = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            requiredGroupPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            observeHierarchyAndAdd: true,
            pathFromGroupId: child.Id,
            includeStartGroupInResult: true
        );

        Assert.Contains(child.Id, path);
        Assert.Contains(parent.Id, path);
        Assert.DoesNotContain(grandparent.Id, path);

        var grandparentRole = db.GroupRoles.First(gr => gr.GroupId == grandparent.Id);
        user.GroupRoles = user.GroupRoles.Concat(new[] { grandparentRole }).ToList();
        grandparentRole.RoleUserMembers.Add(user);

        var path2 = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            requiredGroupPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            observeHierarchyAndAdd: true,
            pathFromGroupId: child.Id,
            includeStartGroupInResult: true
        );

        Assert.Contains(child.Id, path2);
        Assert.Contains(parent.Id, path2);
        Assert.Contains(grandparent.Id, path2);
    }

    [Fact]
    public void GetAuthorizedGroupIds_DiamondGraph_HandlesMultipleParents()
    {
        using var db = CreateInMemoryDb();

        var (user, parentA, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: true);

        var parentB = new Group { Id = Guid.NewGuid(), Name = "ParentB", Roles = new List<GroupRole>() };
        var parentBRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentBRole", Group = parentB, GroupId = parentB.Id, Permissions = new List<GroupPermission>() };
        parentB.Roles.Add(parentBRole);

        var linkB = new GroupParentChildLink { ParentId = parentB.Id, Parent = parentB, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };

        parentB.Children = new List<GroupParentChildLink> { linkB };
        child.Parents.Add(linkB);

        db.Groups.Add(parentB);
        db.GroupRoles.Add(parentBRole);
        db.GroupParentChildLinks.Add(linkB);

        // Without EditHierarchy
        parentBRole.RoleUserMembers.Add(user);
        user.GroupRoles = user.GroupRoles.Concat(new[] { parentBRole }).ToList();

        db.SaveChanges();

        var path = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            requiredGroupPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            observeHierarchyAndAdd: true,
            pathFromGroupId: child.Id,
            includeStartGroupInResult: true
        );

        Assert.Contains(child.Id, path);
        Assert.Contains(parentA.Id, path);
        Assert.DoesNotContain(parentB.Id, path);
    }

    [Fact]
    public void GetAuthorizedGroupIds_PersistedAppRole_WorksWithSaveChanges()
    {
        using var db = CreateInMemoryDb();

        var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: false);

        var appRole = new API.Data.ApplicationRole { Id = Guid.NewGuid(), Name = "PersistedApp", Permissions = new List<API.Data.ApplicationPermission> { new API.Data.ApplicationPermission(PermissionIdentifiers.CreateGroup) } };
        db.ApplicationRoles.Add(appRole);
        db.SaveChanges();

        user.AppRoles = new List<API.Data.ApplicationRole> { appRole };
        db.SaveChanges();

        var result = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            requiredGroupPermissions: new[] { PermissionIdentifiers.CreateGroup },
            ignoreGroupMembership: true
        );

        Assert.Contains(parent.Id, result);
        Assert.Contains(child.Id, result);
    }

    [Fact]
    public void GetAuthorizedGroupIds_ObserveHierarchy_StartExcludedWhenFlagFalse()
    {
        using var db = CreateInMemoryDb();

        var (user, grandparent, parent, child) = SeedThreeLevelHierarchy(db, grantPermissionOnGrandparent: false, grantPermissionOnParent: true);

        var path = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            requiredGroupPermissions: new[] { PermissionIdentifiers.EditHierarchy },
            observeHierarchyAndAdd: true,
            pathFromGroupId: child.Id,
            includeStartGroupInResult: false
        );

        Assert.DoesNotContain(child.Id, path);
        Assert.Contains(parent.Id, path);
    }

    [Fact]
    public void GetAuthorizedGroupIds_MultipleAppRoles_AnyMatches()
    {
        using var db = CreateInMemoryDb();

        var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: false);

        var appRoleA = new API.Data.ApplicationRole { Id = Guid.NewGuid(), Name = "AppA", Permissions = new List<API.Data.ApplicationPermission> { new API.Data.ApplicationPermission(PermissionIdentifiers.DeleteRole) } };
        var appRoleB = new API.Data.ApplicationRole { Id = Guid.NewGuid(), Name = "AppB", Permissions = new List<API.Data.ApplicationPermission> { new API.Data.ApplicationPermission(PermissionIdentifiers.CreateGroup) } };

        user.AppRoles = new List<API.Data.ApplicationRole> { appRoleA, appRoleB };

        var result = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            requiredGroupPermissions: new[] { PermissionIdentifiers.CreateGroup }
        );

        Assert.Contains(parent.Id, result);
        Assert.DoesNotContain(child.Id, result);
    }

    [Fact]
    public async Task GetDescendantParentChildLinks_ReturnsAllDescendantEdges()
    {
        using var db = CreateInMemoryDb();

        // Root has the subgroups a and b, and a has the subgroup c.
        var root = new Group { Id = Guid.NewGuid(), Name = "Root", Roles = new List<GroupRole>() };
        var a = new Group { Id = Guid.NewGuid(), Name = "A", Roles = new List<GroupRole>() };
        var b = new Group { Id = Guid.NewGuid(), Name = "B", Roles = new List<GroupRole>() };
        var c = new Group { Id = Guid.NewGuid(), Name = "C", Roles = new List<GroupRole>() };

        var linkRootA = new GroupParentChildLink { ParentId = root.Id, Parent = root, ChildId = a.Id, Child = a, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };
        var linkRootB = new GroupParentChildLink { ParentId = root.Id, Parent = root, ChildId = b.Id, Child = b, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };
        var linkAC = new GroupParentChildLink { ParentId = a.Id, Parent = a, ChildId = c.Id, Child = c, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };

        root.Children = new List<GroupParentChildLink> { linkRootA, linkRootB };
        a.Parents = new List<GroupParentChildLink> { linkRootA };
        a.Children = new List<GroupParentChildLink> { linkAC };
        b.Parents = new List<GroupParentChildLink> { linkRootB };
        c.Parents = new List<GroupParentChildLink> { linkAC };

        db.Groups.AddRange(root, a, b, c);
        db.GroupParentChildLinks.AddRange(linkRootA, linkRootB, linkAC);
        db.SaveChanges();

        var edges = await GroupAccessHelper.GetDescendantParentChildLinks(db, root.Id);

        var expected = new List<(Guid ParentId, Guid ChildId)> { (root.Id, a.Id), (root.Id, b.Id), (a.Id, c.Id) };

        foreach (var e in expected)
            Assert.Contains(e, edges);

        Assert.Equal(expected.Count, edges.Count);
    }

    [Fact]
    public void GetAuthorizedGroupIds_CopyPermissionToChilds_CustomPermission_WorksForGroupAndAppPermissions()
    {
        using var db = CreateInMemoryDb();

        var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: false, childIsArchived: false);

        // With the right in the parent group
        var parentRole = db.GroupRoles.First(gr => gr.GroupId == parent.Id);
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteGroupProtocols));
        db.SaveChanges();

        var resA = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            observeParentsAndAdd: true,
            copyPermissionToChilds: new[] { PermissionIdentifiers.WriteGroupProtocols }
        );

        Assert.Contains(child.Id, resA);

        // With the right for all groups and as a member of the parent group
        var toRemove = parentRole.Permissions.FirstOrDefault(p => p.Identifier == PermissionIdentifiers.WriteGroupProtocols);
        if (toRemove != null)
        {
            parentRole.Permissions.Remove(toRemove);
        }
        var appRole = new API.Data.ApplicationRole { Id = Guid.NewGuid(), Name = "AppWrite", Permissions = new List<API.Data.ApplicationPermission> { new API.Data.ApplicationPermission(PermissionIdentifiers.WriteGroupProtocols) } };
        user.AppRoles = new List<API.Data.ApplicationRole> { appRole };

        var resB = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            observeParentsAndAdd: true,
            copyPermissionToChilds: new[] { PermissionIdentifiers.WriteGroupProtocols }
        );

        Assert.Contains(child.Id, resB);

        // Without the right
        user.AppRoles = Array.Empty<API.Data.ApplicationRole>();

        var resC = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            observeParentsAndAdd: true,
            copyPermissionToChilds: new[] { PermissionIdentifiers.WriteGroupProtocols }
        );

        Assert.DoesNotContain(child.Id, resC);
    }

    [Fact]
    public void GetAuthorizedGroupIds_IgnoreGroupMembership_NoAppPermission_ReturnsEmpty()
    {
        using var db = CreateInMemoryDb();
        var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: false, childIsArchived: false);

        var res = GroupAccessHelper.GetAuthorizedGroupIds(
            user,
            dbContext: db,
            requiredGroupPermissions: new[] { PermissionIdentifiers.CreateGroup },
            ignoreGroupMembership: true
        );

        Assert.Empty(res);
    }

    [Fact]
    public void IsAuthorizedForGroup_AppPermissionAsMember_AllowsAccess_ArchivedHandled()
    {
        using var db = CreateInMemoryDb();
        var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: false, childIsArchived: true);

        var appRole = new API.Data.ApplicationRole { Id = Guid.NewGuid(), Name = "AppCreate", Permissions = new List<API.Data.ApplicationPermission> { new API.Data.ApplicationPermission(PermissionIdentifiers.CreateGroup) } };
        user.AppRoles = new List<API.Data.ApplicationRole> { appRole };

        Assert.True(GroupAccessHelper.IsAuthorizedForGroup(user, parent.Id, dbContext: db, requiredGroupPermissions: new[] { PermissionIdentifiers.CreateGroup }));

        Assert.False(GroupAccessHelper.IsAuthorizedForGroup(user, child.Id, dbContext: db));

        var canSeeArchivedChild = GroupAccessHelper.IsAuthorizedForGroup(user, child.Id, dbContext: db, includeArchivedGroups: true);
        Assert.False(canSeeArchivedChild); // No member and no right in the subgroup
    }
}