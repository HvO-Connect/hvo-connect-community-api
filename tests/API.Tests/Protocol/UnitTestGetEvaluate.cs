using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using API;
using API.Controllers;
using API.Data;
using HVO.Domain;
using HVO.Domain.Data;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Minio;
using Minio.DataModel.Args;
using NSubstitute;
using OpenSearch.Client;

namespace API.Tests.Protocol;

public class UnitTestGetEvaluate
{
    private static ApplicationDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options);
    }

    private static (UserEntity user, Group group) SeedUserWithGroup(ApplicationDbContext db, bool withManageProtocols)
    {
        var group = new Group
        {
            Id = Guid.NewGuid(),
            Name = "G-Alpha",
            Roles = new List<GroupRole>()
        };

        var role = new GroupRole
        {
            Id = Guid.NewGuid(),
            Name = "Manager",
            Group = group,
            GroupId = group.Id,
            Permissions = new List<GroupPermission>()
        };

        if (withManageProtocols)
        {
            role.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols));
        }

        group.Roles.Add(role);

        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "test-user",
            Name = "Test User",
            FirstName = "Test",
            LastName = "User",
            OwnedGroups = new List<Group>(),
            AppRoles = Array.Empty<ApplicationRole>(),
            GroupRoles = new List<GroupRole> { role }
        };

        role.RoleUserMembers.Add(user);

        db.Groups.Add(group);
        db.GroupRoles.Add(role);
        db.UserEntities.Add(user);
        db.SaveChanges();

        return (user, group);
    }

    private static (Group parentGroup, Group childGroup, API.Data.GroupParentChildLink link) SeedParentChildGroups(
        ApplicationDbContext db,
        UserEntity user,
        bool parentHasManageProtocols,
        List<string>? allowedTemplateIdsToEvaluate = null,
        List<string>? allowedTemplateIdsToView = null)
    {
        var parentGroup = new Group
        {
            Id = Guid.NewGuid(),
            Name = "G-Parent",
            Roles = new List<GroupRole>()
        };

        var parentRole = new GroupRole
        {
            Id = Guid.NewGuid(),
            Name = "ParentManager",
            Group = parentGroup,
            GroupId = parentGroup.Id,
            Permissions = new List<GroupPermission>()
        };

        if (parentHasManageProtocols)
        {
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols));
        }

        parentGroup.Roles.Add(parentRole);

        var childGroup = new Group
        {
            Id = Guid.NewGuid(),
            Name = "G-Child",
            Roles = new List<GroupRole>()
        };

        var childRole = new GroupRole
        {
            Id = Guid.NewGuid(),
            Name = "ChildRole",
            Group = childGroup,
            GroupId = childGroup.Id,
            Permissions = new List<GroupPermission>()
        };

        childGroup.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink
        {
            ParentId = parentGroup.Id,    
            Parent = parentGroup,
            ChildId = childGroup.Id,
            Child = childGroup,
            AllowedTemplateIdsToEvaluate = allowedTemplateIdsToEvaluate ?? new List<string>(),
            AllowedTemplateIdsToView = allowedTemplateIdsToView ?? new List<string>()
        };

        parentGroup.Children = new List<API.Data.GroupParentChildLink> { link };
        childGroup.Parents = new List<API.Data.GroupParentChildLink> { link };

        var groupRolesList = user.GroupRoles.ToList();
        if (!groupRolesList.Contains(parentRole))
        {
            groupRolesList.Add(parentRole);
            user.GroupRoles = groupRolesList;
        }

        db.Groups.Add(parentGroup);
        db.Groups.Add(childGroup);
        db.GroupRoles.Add(parentRole);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        return (parentGroup, childGroup, link);
    }

    private static (Group childGroup, API.Data.GroupParentChildLink link) SeedAdditionalChildGroupForUser(
        ApplicationDbContext db,
        Group parentGroup,
        UserEntity user,
        string childGroupName = "G-Child-2",
        List<string>? allowedTemplateIdsToEvaluate = null,
        List<string>? allowedTemplateIdsToView = null)
    {
        if (db.Entry(parentGroup).State == EntityState.Detached)
        {
            db.Groups.Attach(parentGroup);
        }

        var childGroup = new Group
        {
            Id = Guid.NewGuid(),
            Name = childGroupName,
            Roles = new List<GroupRole>()
        };

        var childRole = new GroupRole
        {
            Id = Guid.NewGuid(),
            Name = $"{childGroupName}-Role",
            Group = childGroup,
            GroupId = childGroup.Id,
            Permissions = new List<GroupPermission>()
        };

        childGroup.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink
        {
            ParentId = parentGroup.Id,
            Parent = parentGroup,
            ChildId = childGroup.Id,
            Child = childGroup,
            AllowedTemplateIdsToEvaluate = allowedTemplateIdsToEvaluate ?? new List<string>(),
            AllowedTemplateIdsToView = allowedTemplateIdsToView ?? new List<string>()
        };

        parentGroup.Children ??= new List<API.Data.GroupParentChildLink>();
        parentGroup.Children.Add(link);

        childGroup.Parents = new List<API.Data.GroupParentChildLink> { link };

        var groupRolesList = user.GroupRoles?.ToList() ?? new List<GroupRole>();
        if (!groupRolesList.Contains(childRole))
        {
            groupRolesList.Add(childRole);
            user.GroupRoles = groupRolesList;
        }

        db.Groups.Add(childGroup);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);

        db.SaveChanges();

        return (childGroup, link);
    }

    private static DefaultHttpContext CreateHttpContextFor(UserEntity user)
    {
        var http = new DefaultHttpContext();
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())
        }, "TestAuth");
        http.User = new ClaimsPrincipal(identity);
        return http;
    }

    [Fact]
    public async Task permissionCheck_ShouldReturnTrue_WhenUserIsAllowedToGet()
    {
        using var db = CreateInMemoryDb();
        var (user, group) = SeedUserWithGroup(db, withManageProtocols: true);

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        // The constructor checks whether the bucket exists.
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var searchResponse = Substitute.For<ISearchResponse<ProtocolOwner>>();
        var protocolOwner = new ProtocolOwner
        {
            Id = "prot-1",
            userID = user.Id.ToString(),
            groupID = new List<string> { group.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "tmpl-1",
                version = 1,
                State = ProtocolState.InApproval,
                date = DateTime.UtcNow,
                markAsDraft = false,
                Schema = new List<FilledSchema>()
            }
        };

        var hit = Substitute.For<IHit<ProtocolOwner>>();
        hit.Id.Returns(protocolOwner.Id);
        hit.Source.Returns(protocolOwner);

        searchResponse.IsValid.Returns(true);
        searchResponse.Documents.Returns(new List<ProtocolOwner> { protocolOwner });
        searchResponse.Hits.Returns(new List<IHit<ProtocolOwner>> { hit });

        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResponse));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = CreateHttpContextFor(user)
            }
        };

        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);

        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(list);
        Assert.Equal("prot-1", list.First().Id);
    }

    [Fact]
    public async Task permissionCheckFailed_ShouldReturnFalse_WhenUserIsNotAllowedToGet()
    {
        using var db = CreateInMemoryDb();
        var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = CreateHttpContextFor(user)
            }
        };

        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);

        Assert.IsType<ForbidResult>(action.Result);
    }

    [Fact]
    public async Task permissionCheck_ShouldVerifyViewTemplatesContainEvaluateTemplates()
    {
        using var db = CreateInMemoryDb();
        var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);

        // Templates that can be evaluated must also be visible.
        var evaluateTemplates = new List<string> { "template-x", "template-y" };
        var viewTemplates = new List<string> { "template-x", "template-y", "template-z" };

        var (parentGroup, childGroup, link) = SeedParentChildGroups(
            db,
            user,
            parentHasManageProtocols: true,
            allowedTemplateIdsToEvaluate: evaluateTemplates,
            allowedTemplateIdsToView: viewTemplates);

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = CreateHttpContextFor(user)
            }
        };

        Assert.NotNull(link.AllowedTemplateIdsToEvaluate);
        Assert.NotNull(link.AllowedTemplateIdsToView);

        foreach (var evalTemplate in link.AllowedTemplateIdsToEvaluate)
        {
            Assert.Contains(evalTemplate, link.AllowedTemplateIdsToView);
        }

        // More templates can be visible.
        Assert.True(link.AllowedTemplateIdsToView.Count >= link.AllowedTemplateIdsToEvaluate.Count);
        Assert.Contains("template-z", link.AllowedTemplateIdsToView);
        Assert.DoesNotContain("template-z", link.AllowedTemplateIdsToEvaluate);
    }

    [Fact]
    public async Task ParentPerspective_IsAllowedAsync_WhenViewContainsTemplate()
    {
        using var db = CreateInMemoryDb();
        // Only a member of the parent group
        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);

        var parentRole = parentGroup.Roles.First();
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols));

        // The user is not a member of this group.
        var childGroup = new Group
        {
            Id = Guid.NewGuid(),
            Name = "Child-P",
            Roles = new List<GroupRole>()
        };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildP-Role", Group = childGroup, GroupId = childGroup.Id, Permissions = new List<GroupPermission>() };
        childGroup.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink
        {
            ParentId = parentGroup.Id,
            Parent = parentGroup,
            ChildId = childGroup.Id,
            Child = childGroup,
            AllowedTemplateIdsToView = new List<string> { "tmpl-42" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        parentGroup.Children = new List<API.Data.GroupParentChildLink> { link };
        childGroup.Parents = new List<API.Data.GroupParentChildLink> { link };

        db.Groups.Add(childGroup);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        var allowed = await auth.IsAllowedAsync("tmpl-42", new[] { childGroup.Id });
        Assert.True(allowed);

        var notOk = await auth.IsAllowedForChildAsync("other-tmpl", new[] { childGroup.Id });
        Assert.False(notOk);
    }

    [Fact]
    public async Task ParentPerspective_NoManageChildGroupProtocols_ShouldFail()
    {
        using var db = CreateInMemoryDb();

        // Without ManageChildGroupProtocols
        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);

        var childGroup = new Group { Id = Guid.NewGuid(), Name = "Child-Fail", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildFail-Role", Group = childGroup, GroupId = childGroup.Id, Permissions = new List<GroupPermission>() };
        childGroup.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink
        {
            ParentId = parentGroup.Id,
            Parent = parentGroup,
            ChildId = childGroup.Id,
            Child = childGroup,
            AllowedTemplateIdsToView = new List<string> { "tmpl-fail" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        parentGroup.Children = new List<API.Data.GroupParentChildLink> { link };
        childGroup.Parents = new List<API.Data.GroupParentChildLink> { link };

        db.Groups.Add(childGroup);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        var allowed = await auth.IsAllowedAsync("tmpl-fail", new[] { childGroup.Id });
        Assert.False(allowed);
    }

    [Fact]
    public async Task ParentPerspective_WithManageChildGroupProtocols_MultipleTemplates_Allows()
    {
        using var db = CreateInMemoryDb();

        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);
        var parentRole = parentGroup.Roles.First();
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols));

        var childGroup = new Group { Id = Guid.NewGuid(), Name = "Child-Multi", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildMulti-Role", Group = childGroup, GroupId = childGroup.Id, Permissions = new List<GroupPermission>() };
        childGroup.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink
        {
            ParentId = parentGroup.Id,
            Parent = parentGroup,
            ChildId = childGroup.Id,
            Child = childGroup,
            AllowedTemplateIdsToView = new List<string> { "t-a", "t-b", "t-c" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        parentGroup.Children = new List<API.Data.GroupParentChildLink> { link };
        childGroup.Parents = new List<API.Data.GroupParentChildLink> { link };

        db.Groups.Add(childGroup);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        Assert.True(await auth.IsAllowedAsync("t-a", new[] { childGroup.Id }));
        Assert.True(await auth.IsAllowedAsync("t-b", new[] { childGroup.Id }));
        Assert.True(await auth.IsAllowedAsync("t-c", new[] { childGroup.Id }));
    }

    [Fact]
    public async Task ParentWithManageProtocols_ButNotChildManage_ShouldFailForChild_ButAllowOwnGroup()
    {
        using var db = CreateInMemoryDb();

        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: true);
        // Without ManageChildGroupProtocols

        var childGroup = new Group { Id = Guid.NewGuid(), Name = "Child-Own", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildOwn-Role", Group = childGroup, GroupId = childGroup.Id, Permissions = new List<GroupPermission>() };
        childGroup.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink
        {
            ParentId = parentGroup.Id,
            Parent = parentGroup,
            ChildId = childGroup.Id,
            Child = childGroup,
            AllowedTemplateIdsToView = new List<string> { "tmpl-own" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        parentGroup.Children = new List<API.Data.GroupParentChildLink> { link };
        childGroup.Parents = new List<API.Data.GroupParentChildLink> { link };

        db.Groups.Add(childGroup);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        // Not allowed for the subgroup
        var allowedChild = await auth.IsAllowedAsync("tmpl-own", new[] { childGroup.Id });
        Assert.False(allowedChild);

        // Allowed for the own group
        var allowedOwn = await auth.IsAllowedAsync("tmpl-own", new[] { parentGroup.Id });
        Assert.True(allowedOwn);
    }

    [Fact]
    public async Task ParentPerspective_AllowedToEvaluateOnly_ButNotToView_ShouldFail()
    {
        using var db = CreateInMemoryDb();

        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);
        var parentRole = parentGroup.Roles.First();
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols));

        var childGroup = new Group { Id = Guid.NewGuid(), Name = "Child-EvalOnly", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildEvalOnly-Role", Group = childGroup, GroupId = childGroup.Id, Permissions = new List<GroupPermission>() };
        childGroup.Roles.Add(childRole);

        // The template can be evaluated, but is not visible.
        var link = new API.Data.GroupParentChildLink
        {
            ParentId = parentGroup.Id,
            Parent = parentGroup,
            ChildId = childGroup.Id,
            Child = childGroup,
            AllowedTemplateIdsToEvaluate = new List<string> { "tmpl-secret" },
            AllowedTemplateIdsToView = new List<string> { "other-tmpl" }
        };

        parentGroup.Children = new List<API.Data.GroupParentChildLink> { link };
        childGroup.Parents = new List<API.Data.GroupParentChildLink> { link };

        db.Groups.Add(childGroup);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        var allowed = await auth.IsAllowedAsync("tmpl-secret", new[] { childGroup.Id });
        Assert.False(allowed);
    }

    [Fact]
    public async Task ParentTransitiveViewPropagation_ToGrandchild_ShouldAllow()
    {
        using var db = CreateInMemoryDb();

        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);
        var parentRole = parentGroup.Roles.First();
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols));

        var child1 = new Group { Id = Guid.NewGuid(), Name = "Child-Level1", Roles = new List<GroupRole>() };
        var child1Role = new GroupRole { Id = Guid.NewGuid(), Name = "Child1-Role", Group = child1, GroupId = child1.Id, Permissions = new List<GroupPermission>() };
        child1.Roles.Add(child1Role);

        var child2 = new Group { Id = Guid.NewGuid(), Name = "Child-Level2", Roles = new List<GroupRole>() };
        var child2Role = new GroupRole { Id = Guid.NewGuid(), Name = "Child2-Role", Group = child2, GroupId = child2.Id, Permissions = new List<GroupPermission>() };
        child2.Roles.Add(child2Role);

        var link1 = new API.Data.GroupParentChildLink
        {
            ParentId = parentGroup.Id,
            Parent = parentGroup,
            ChildId = child1.Id,
            Child = child1,
            AllowedTemplateIdsToView = new List<string> { "tmpl-chain" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        var link2 = new API.Data.GroupParentChildLink
        {
            ParentId = child1.Id,
            Parent = child1,
            ChildId = child2.Id,
            Child = child2,
            AllowedTemplateIdsToView = new List<string> { "tmpl-chain" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        parentGroup.Children = new List<API.Data.GroupParentChildLink> { link1 };
        child1.Parents = new List<API.Data.GroupParentChildLink> { link1 };
        child1.Children = new List<API.Data.GroupParentChildLink> { link2 };
        child2.Parents = new List<API.Data.GroupParentChildLink> { link2 };

        db.Groups.Add(child1);
        db.GroupRoles.Add(child1Role);
        db.Groups.Add(child2);
        db.GroupRoles.Add(child2Role);
        db.GroupParentChildLinks.Add(link1);
        db.GroupParentChildLinks.Add(link2);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        var allowed = await auth.IsAllowedAsync("tmpl-chain", new[] { child2.Id });
        Assert.True(allowed);
    }

    [Fact]
    public async Task ParentWithoutManageChildGroupProtocols_TransitivePropagation_ShouldFail()
    {
        using var db = CreateInMemoryDb();

        // Without ManageChildGroupProtocols
        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);

        var child1 = new Group { Id = Guid.NewGuid(), Name = "Child-Level1-F", Roles = new List<GroupRole>() };
        var child1Role = new GroupRole { Id = Guid.NewGuid(), Name = "Child1F-Role", Group = child1, GroupId = child1.Id, Permissions = new List<GroupPermission>() };
        child1.Roles.Add(child1Role);

        var child2 = new Group { Id = Guid.NewGuid(), Name = "Child-Level2-F", Roles = new List<GroupRole>() };
        var child2Role = new GroupRole { Id = Guid.NewGuid(), Name = "Child2F-Role", Group = child2, GroupId = child2.Id, Permissions = new List<GroupPermission>() };
        child2.Roles.Add(child2Role);

        var link1 = new API.Data.GroupParentChildLink
        {
            ParentId = parentGroup.Id,
            Parent = parentGroup,
            ChildId = child1.Id,
            Child = child1,
            AllowedTemplateIdsToView = new List<string> { "tmpl-chain" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        var link2 = new API.Data.GroupParentChildLink
        {
            ParentId = child1.Id,
            Parent = child1,
            ChildId = child2.Id,
            Child = child2,
            AllowedTemplateIdsToView = new List<string> { "tmpl-chain" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        parentGroup.Children = new List<API.Data.GroupParentChildLink> { link1 };
        child1.Parents = new List<API.Data.GroupParentChildLink> { link1 };
        child1.Children = new List<API.Data.GroupParentChildLink> { link2 };
        child2.Parents = new List<API.Data.GroupParentChildLink> { link2 };

        db.Groups.Add(child1);
        db.GroupRoles.Add(child1Role);
        db.Groups.Add(child2);
        db.GroupRoles.Add(child2Role);
        db.GroupParentChildLinks.Add(link1);
        db.GroupParentChildLinks.Add(link2);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        // Without this right, subgroups on lower levels are not allowed either.
        var allowed = await auth.IsAllowedAsync("tmpl-chain", new[] { child2.Id });
        Assert.False(allowed);
    }

    [Fact]
    public async Task Controller_ParentPerspective_IsAllowed_WhenViewContainsTemplate()
    {
        using var db = CreateInMemoryDb();
        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);

        var parentRole = parentGroup.Roles.First();
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols));

        var child = new Group { Id = Guid.NewGuid(), Name = "C-ctrl-1", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "C-ctrl-1-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        child.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink { ParentId = parentGroup.Id, Parent = parentGroup, ChildId = child.Id, Child = child, AllowedTemplateIdsToView = new List<string>{"tmpl-ctrl-allow"}, AllowedTemplateIdsToEvaluate = new List<string>() };
        parentGroup.Children = new List<API.Data.GroupParentChildLink>{ link };
        child.Parents = new List<API.Data.GroupParentChildLink>{ link };

        db.Groups.Add(child);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var response = Substitute.For<ISearchResponse<ProtocolOwner>>();
        var proto = new ProtocolOwner { Id = "p-ctrl-1", userID = Guid.NewGuid().ToString(), groupID = new List<string>{ child.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-ctrl-allow", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var hit = Substitute.For<IHit<ProtocolOwner>>();
        hit.Id.Returns(proto.Id);
        hit.Source.Returns(proto);
        response.IsValid.Returns(true);
        response.Documents.Returns(new List<ProtocolOwner>{ proto });
        response.Hits.Returns(new List<IHit<ProtocolOwner>>{ hit });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(response));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };

        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(list);
        Assert.Equal("p-ctrl-1", list.First().Id);
    }

    [Fact]
    public async Task Controller_ParentPerspective_NoManageChildGroupProtocols_ShouldForbid()
    {
        using var db = CreateInMemoryDb();
        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);

        // Without ManageChildGroupProtocols
        var child = new Group { Id = Guid.NewGuid(), Name = "C-ctrl-2", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "C-ctrl-2-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        child.Roles.Add(childRole);
        var link = new API.Data.GroupParentChildLink { ParentId = parentGroup.Id, Parent = parentGroup, ChildId = child.Id, Child = child, AllowedTemplateIdsToView = new List<string>{"tmpl-ctrl-x"}, AllowedTemplateIdsToEvaluate = new List<string>() };
        parentGroup.Children = new List<API.Data.GroupParentChildLink>{ link };
        child.Parents = new List<API.Data.GroupParentChildLink>{ link };

        db.Groups.Add(child);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };

        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        Assert.IsType<ForbidResult>(action.Result);
    }

    [Fact]
    public async Task Controller_ParentPerspective_WithManageChildGroupProtocols_MultipleTemplates_Allows()
    {
        using var db = CreateInMemoryDb();
        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);
        var parentRole = parentGroup.Roles.First();
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols));

        var child = new Group { Id = Guid.NewGuid(), Name = "C-ctrl-3", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "C-ctrl-3-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        child.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink { ParentId = parentGroup.Id, Parent = parentGroup, ChildId = child.Id, Child = child, AllowedTemplateIdsToView = new List<string>{"t-a","t-b","t-c"}, AllowedTemplateIdsToEvaluate = new List<string>() };
        parentGroup.Children = new List<API.Data.GroupParentChildLink>{ link };
        child.Parents = new List<API.Data.GroupParentChildLink>{ link };

        db.Groups.Add(child);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var response = Substitute.For<ISearchResponse<ProtocolOwner>>();
        var proto = new ProtocolOwner { Id = "p-ctrl-3", userID = Guid.NewGuid().ToString(), groupID = new List<string>{ child.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "t-b", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var hit = Substitute.For<IHit<ProtocolOwner>>();
        hit.Id.Returns(proto.Id);
        hit.Source.Returns(proto);
        response.IsValid.Returns(true);
        response.Documents.Returns(new List<ProtocolOwner>{ proto });
        response.Hits.Returns(new List<IHit<ProtocolOwner>>{ hit });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(response));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };

        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(list);
        Assert.Equal("p-ctrl-3", list.First().Id);
    }

    [Fact]
    public async Task Controller_ParentWithManageProtocols_ButNotChildManage_FailChild_ButAllowParent()
    {
        using var db = CreateInMemoryDb();
        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: true);

        var child = new Group { Id = Guid.NewGuid(), Name = "C-ctrl-4", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "C-ctrl-4-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        child.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink { ParentId = parentGroup.Id, Parent = parentGroup, ChildId = child.Id, Child = child, AllowedTemplateIdsToView = new List<string>{"tmpl-own"}, AllowedTemplateIdsToEvaluate = new List<string>() };
        parentGroup.Children = new List<API.Data.GroupParentChildLink>{ link };
        child.Parents = new List<API.Data.GroupParentChildLink>{ link };

        db.Groups.Add(child);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        // Protocol of the subgroup: not found
        var emptyResp = Substitute.For<ISearchResponse<ProtocolOwner>>();
        emptyResp.IsValid.Returns(true);
        emptyResp.Documents.Returns(new List<ProtocolOwner>());
        emptyResp.Hits.Returns(new List<IHit<ProtocolOwner>>());
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(emptyResp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var actionChild = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        Assert.IsType<NotFoundResult>(actionChild.Result);

        // Protocol of the parent group: found
        var respParent = Substitute.For<ISearchResponse<ProtocolOwner>>();
        var proto = new ProtocolOwner { Id = "p-ctrl-parent", userID = Guid.NewGuid().ToString(), groupID = new List<string>{ parentGroup.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-own", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var hit = Substitute.For<IHit<ProtocolOwner>>();
        hit.Id.Returns(proto.Id);
        hit.Source.Returns(proto);
        respParent.IsValid.Returns(true);
        respParent.Documents.Returns(new List<ProtocolOwner>{ proto });
        respParent.Hits.Returns(new List<IHit<ProtocolOwner>>{ hit });

        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(respParent));

        var actionParent = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        var ok = Assert.IsType<OkObjectResult>(actionParent.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(list);
        Assert.Equal("p-ctrl-parent", list.First().Id);
    }

    [Fact]
    public async Task Controller_ParentPerspective_AllowedToEvaluateOnly_ButNotToView_ShouldNotReturn()
    {
        using var db = CreateInMemoryDb();
        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);
        var parentRole = parentGroup.Roles.First();
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols));

        var child = new Group { Id = Guid.NewGuid(), Name = "C-ctrl-5", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "C-ctrl-5-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        child.Roles.Add(childRole);

        // The template can be evaluated, but is not visible.
        var link = new API.Data.GroupParentChildLink { ParentId = parentGroup.Id, Parent = parentGroup, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>{"tmpl-secret"}, AllowedTemplateIdsToView = new List<string>{"other-tmpl"} };
        parentGroup.Children = new List<API.Data.GroupParentChildLink>{ link };
        child.Parents = new List<API.Data.GroupParentChildLink>{ link };

        db.Groups.Add(child);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var empty = Substitute.For<ISearchResponse<ProtocolOwner>>();
        empty.IsValid.Returns(true);
        empty.Documents.Returns(new List<ProtocolOwner>());
        empty.Hits.Returns(new List<IHit<ProtocolOwner>>());
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(empty));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        Assert.IsType<NotFoundResult>(action.Result);
    }

    [Fact]
    public async Task Controller_ChildPerspective_ParentAllowsEvaluate_AndOwnProtocol_ReturnsBoth()
    {
        using var db = CreateInMemoryDb();

        // Only a member of the subgroup
        var (user, childGroup) = SeedUserWithGroup(db, withManageProtocols: true);

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent-Eval", Roles = new List<GroupRole>() };
        var pR = new GroupRole { Id = Guid.NewGuid(), Name = "Parent-Eval-Role", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
        parent.Roles.Add(pR);

        var link = new API.Data.GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = childGroup.Id, Child = childGroup, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-parent-eval" }, AllowedTemplateIdsToView = new List<string>() };
        parent.Children = new List<API.Data.GroupParentChildLink>{ link };
        childGroup.Parents = childGroup.Parents == null ? new List<API.Data.GroupParentChildLink>{ link } : childGroup.Parents.Concat(new[] { link }).ToList();

        db.Groups.Add(parent); db.GroupRoles.Add(pR); db.GroupParentChildLinks.Add(link); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>(); var osClient = Substitute.For<IOpenSearchClient>(); var minio = Substitute.For<IMinioClient>(); var mediator = Substitute.For<IMediator>(); minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        // One protocol of the parent group and one of the subgroup
        var resp = Substitute.For<ISearchResponse<ProtocolOwner>>();
        var protoParent = new ProtocolOwner { Id = "parent-proto-eval", userID = Guid.NewGuid().ToString(), groupID = new List<string>{ parent.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-parent-eval", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var protoChild = new ProtocolOwner { Id = "child-proto-own", userID = Guid.NewGuid().ToString(), groupID = new List<string>{ childGroup.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-child-own", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };

        var hitParent = Substitute.For<IHit<ProtocolOwner>>(); hitParent.Id.Returns(protoParent.Id); hitParent.Source.Returns(protoParent);
        var hitChild = Substitute.For<IHit<ProtocolOwner>>(); hitChild.Id.Returns(protoChild.Id); hitChild.Source.Returns(protoChild);

        resp.IsValid.Returns(true);
        resp.Documents.Returns(new List<ProtocolOwner>{ protoParent, protoChild });
        resp.Hits.Returns(new List<IHit<ProtocolOwner>>{ hitParent, hitChild });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(resp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);

        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Equal(2, list.Count);
        Assert.Contains(list, p => p.Id == "parent-proto-eval");
        Assert.Contains(list, p => p.Id == "child-proto-own");
    }

    [Fact]
    public async Task Controller_ChildPerspective_ParentOwnedProtocol_ViewOnly_ShouldNotReturn()
    {
        using var db = CreateInMemoryDb();

        // Only a member of the subgroup
        var (user, childGroup) = SeedUserWithGroup(db, withManageProtocols: true);

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent-Own", Roles = new List<GroupRole>() };
        var pR = new GroupRole { Id = Guid.NewGuid(), Name = "Parent-Own-Role", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
        parent.Roles.Add(pR);

        var link = new API.Data.GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = childGroup.Id, Child = childGroup, AllowedTemplateIdsToView = new List<string>{ "tmpl-parent-view" }, AllowedTemplateIdsToEvaluate = new List<string>() };
        parent.Children = new List<API.Data.GroupParentChildLink>{ link };
        childGroup.Parents = childGroup.Parents == null ? new List<API.Data.GroupParentChildLink>{ link } : childGroup.Parents.Concat(new[] { link }).ToList();

        db.Groups.Add(parent); db.GroupRoles.Add(pR); db.GroupParentChildLinks.Add(link); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>(); var osClient = Substitute.For<IOpenSearchClient>(); var minio = Substitute.For<IMinioClient>(); var mediator = Substitute.For<IMediator>(); minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var emptyResp = Substitute.For<ISearchResponse<ProtocolOwner>>();
        emptyResp.IsValid.Returns(true);
        emptyResp.Documents.Returns(new List<ProtocolOwner>());
        emptyResp.Hits.Returns(new List<IHit<ProtocolOwner>>());
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(emptyResp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);

        // The parent group only shares the template for viewing.
        Assert.IsType<NotFoundResult>(action.Result);
    }

    [Fact]
    public async Task Controller_ParentTransitiveViewPropagation_ToGrandchild_ShouldAllow()
    {
        using var db = CreateInMemoryDb();

        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);
        var parentRole = parentGroup.Roles.First();
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols));

        var child1 = new Group { Id = Guid.NewGuid(), Name = "C-ctrl-chain-1", Roles = new List<GroupRole>() };
        var child1Role = new GroupRole { Id = Guid.NewGuid(), Name = "C-ctrl-chain-1-Role", Group = child1, GroupId = child1.Id, Permissions = new List<GroupPermission>() };
        child1.Roles.Add(child1Role);

        var child2 = new Group { Id = Guid.NewGuid(), Name = "C-ctrl-chain-2", Roles = new List<GroupRole>() };
        var child2Role = new GroupRole { Id = Guid.NewGuid(), Name = "C-ctrl-chain-2-Role", Group = child2, GroupId = child2.Id, Permissions = new List<GroupPermission>() };
        child2.Roles.Add(child2Role);

        var link1 = new API.Data.GroupParentChildLink
        {
            ParentId = parentGroup.Id,
            Parent = parentGroup,
            ChildId = child1.Id,
            Child = child1,
            AllowedTemplateIdsToView = new List<string> { "tmpl-chain" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        var link2 = new API.Data.GroupParentChildLink
        {
            ParentId = child1.Id,
            Parent = child1,
            ChildId = child2.Id,
            Child = child2,
            AllowedTemplateIdsToView = new List<string> { "tmpl-chain" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        parentGroup.Children = new List<API.Data.GroupParentChildLink> { link1 };
        child1.Parents = new List<API.Data.GroupParentChildLink> { link1 };
        child1.Children = new List<API.Data.GroupParentChildLink> { link2 };
        child2.Parents = new List<API.Data.GroupParentChildLink> { link2 };

        db.Groups.Add(child1);
        db.GroupRoles.Add(child1Role);
        db.Groups.Add(child2);
        db.GroupRoles.Add(child2Role);
        db.GroupParentChildLinks.Add(link1);
        db.GroupParentChildLinks.Add(link2);
        db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var response = Substitute.For<ISearchResponse<ProtocolOwner>>();
        var proto = new ProtocolOwner { Id = "p-ctrl-chain", userID = Guid.NewGuid().ToString(), groupID = new List<string>{ child2.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-chain", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var hit = Substitute.For<IHit<ProtocolOwner>>();
        hit.Id.Returns(proto.Id);
        hit.Source.Returns(proto);
        response.IsValid.Returns(true);
        response.Documents.Returns(new List<ProtocolOwner>{ proto });
        response.Hits.Returns(new List<IHit<ProtocolOwner>>{ hit });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(response));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };

        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(list);
        Assert.Equal("p-ctrl-chain", list.First().Id);
    }

    [Fact]
    public async Task Controller_ParentWithoutManageChildGroupProtocols_TransitivePropagation_ShouldFail()
    {
        using var db = CreateInMemoryDb();

        // Without ManageChildGroupProtocols
        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);

        var child1 = new Group { Id = Guid.NewGuid(), Name = "C-ctrl-chain-F-1", Roles = new List<GroupRole>() };
        var child1Role = new GroupRole { Id = Guid.NewGuid(), Name = "C-ctrl-chain-F-1-Role", Group = child1, GroupId = child1.Id, Permissions = new List<GroupPermission>() };
        child1.Roles.Add(child1Role);

        var child2 = new Group { Id = Guid.NewGuid(), Name = "C-ctrl-chain-F-2", Roles = new List<GroupRole>() };
        var child2Role = new GroupRole { Id = Guid.NewGuid(), Name = "C-ctrl-chain-F-2-Role", Group = child2, GroupId = child2.Id, Permissions = new List<GroupPermission>() };
        child2.Roles.Add(child2Role);

        var link1 = new API.Data.GroupParentChildLink
        {
            ParentId = parentGroup.Id,
            Parent = parentGroup,
            ChildId = child1.Id,
            Child = child1,
            AllowedTemplateIdsToView = new List<string> { "tmpl-chain" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        var link2 = new API.Data.GroupParentChildLink
        {
            ParentId = child1.Id,
            Parent = child1,
            ChildId = child2.Id,
            Child = child2,
            AllowedTemplateIdsToView = new List<string> { "tmpl-chain" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        parentGroup.Children = new List<API.Data.GroupParentChildLink> { link1 };
        child1.Parents = new List<API.Data.GroupParentChildLink> { link1 };
        child1.Children = new List<API.Data.GroupParentChildLink> { link2 };
        child2.Parents = new List<API.Data.GroupParentChildLink> { link2 };

        db.Groups.Add(child1);
        db.GroupRoles.Add(child1Role);
        db.Groups.Add(child2);
        db.GroupRoles.Add(child2Role);
        db.GroupParentChildLinks.Add(link1);
        db.GroupParentChildLinks.Add(link2);
        db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };

        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        Assert.IsType<ForbidResult>(action.Result);
    }

    [Fact]
    public async Task ChildPerspective_UserInChildWithManageProtocols_ParentAllowsEvaluate_ShouldAllow()
    {
        using var db = CreateInMemoryDb();

        var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent-C1", Roles = new List<GroupRole>() };
        var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentRole-C1", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
        parent.Roles.Add(parentRole);

        var child = new Group { Id = Guid.NewGuid(), Name = "Child-C1", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildRole-C1", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        childRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols));
        child.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink
        {
            ParentId = parent.Id,
            Parent = parent,
            ChildId = child.Id,
            Child = child,
            AllowedTemplateIdsToEvaluate = new List<string> { "tmpl-child" },
            AllowedTemplateIdsToView = new List<string>()
        };

        parent.Children = new List<API.Data.GroupParentChildLink> { link };
        child.Parents = new List<API.Data.GroupParentChildLink> { link };

        var roles = user.GroupRoles.ToList();
        roles.Add(childRole);
        user.GroupRoles = roles;

        db.Groups.Add(parent);
        db.Groups.Add(child);
        db.GroupRoles.Add(parentRole);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        var allowed = await auth.IsAllowedForChildAsync("tmpl-child", new[] { child.Id });
        Assert.True(allowed);
    }

    [Fact]
    public async Task ChildPerspective_UserInChildWithManageProtocols_MultipleParentsAllow_ShouldAllow()
    {
        using var db = CreateInMemoryDb();

        var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);

        var parentA = new Group { Id = Guid.NewGuid(), Name = "Parent-A", Roles = new List<GroupRole>() };
        var parentARole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentA-Role", Group = parentA, GroupId = parentA.Id, Permissions = new List<GroupPermission>() };
        parentA.Roles.Add(parentARole);

        var parentB = new Group { Id = Guid.NewGuid(), Name = "Parent-B", Roles = new List<GroupRole>() };
        var parentBRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentB-Role", Group = parentB, GroupId = parentB.Id, Permissions = new List<GroupPermission>() };
        parentB.Roles.Add(parentBRole);

        var child = new Group { Id = Guid.NewGuid(), Name = "Child-MultiParents", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "Child-Multi-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        childRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols));
        child.Roles.Add(childRole);

        var linkA = new API.Data.GroupParentChildLink { ParentId = parentA.Id, Parent = parentA, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-shared" }, AllowedTemplateIdsToView = new List<string>() };
        var linkB = new API.Data.GroupParentChildLink { ParentId = parentB.Id, Parent = parentB, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-shared1" }, AllowedTemplateIdsToView = new List<string>() };

        parentA.Children = new List<API.Data.GroupParentChildLink>{ linkA };
        parentB.Children = new List<API.Data.GroupParentChildLink>{ linkB };
        child.Parents = new List<API.Data.GroupParentChildLink>{ linkA, linkB };

        var roles = user.GroupRoles.ToList();
        roles.Add(childRole);
        user.GroupRoles = roles;

        db.Groups.Add(parentA);
        db.Groups.Add(parentB);
        db.Groups.Add(child);
        db.GroupRoles.Add(parentARole);
        db.GroupRoles.Add(parentBRole);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(linkA);
        db.GroupParentChildLinks.Add(linkB);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        var allowed = await auth.IsAllowedForChildAsync("tmpl-shared", new[] { child.Id });
        Assert.True(allowed);

        var allowed1 = await auth.IsAllowedForChildAsync("tmpl-shared1", new[] { child.Id });
        Assert.True(allowed1);
    }

    [Fact]
    public async Task ChildPerspective_UserInChildWithManageProtocols_AncestorParentAllowsEvaluate_ShouldAllow()
    {
        using var db = CreateInMemoryDb();

        var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);

        var root = new Group { Id = Guid.NewGuid(), Name = "RootParent", Roles = new List<GroupRole>() };
        var rootRole = new GroupRole { Id = Guid.NewGuid(), Name = "RootRole", Group = root, GroupId = root.Id, Permissions = new List<GroupPermission>() };
        root.Roles.Add(rootRole);

        var intermediate = new Group { Id = Guid.NewGuid(), Name = "IntermediateParent", Roles = new List<GroupRole>() };
        var intermediateRole = new GroupRole { Id = Guid.NewGuid(), Name = "IntermediateRole", Group = intermediate, GroupId = intermediate.Id, Permissions = new List<GroupPermission>() };
        intermediate.Roles.Add(intermediateRole);

        var child = new Group { Id = Guid.NewGuid(), Name = "Child-Deep", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "Child-Deep-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        childRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols));
        child.Roles.Add(childRole);

        var linkRoot = new API.Data.GroupParentChildLink { ParentId = root.Id, Parent = root, ChildId = intermediate.Id, Child = intermediate, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-root" }, AllowedTemplateIdsToView = new List<string>() };
        var linkInter = new API.Data.GroupParentChildLink { ParentId = intermediate.Id, Parent = intermediate, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-root" }, AllowedTemplateIdsToView = new List<string>() };

        root.Children = new List<API.Data.GroupParentChildLink>{ linkRoot };
        intermediate.Parents = new List<API.Data.GroupParentChildLink>{ linkRoot };
        intermediate.Children = new List<API.Data.GroupParentChildLink>{ linkInter };
        child.Parents = new List<API.Data.GroupParentChildLink>{ linkInter };

        var roles = user.GroupRoles.ToList();
        roles.Add(childRole);
        user.GroupRoles = roles;

        db.Groups.Add(root);
        db.Groups.Add(intermediate);
        db.Groups.Add(child);
        db.GroupRoles.Add(rootRole);
        db.GroupRoles.Add(intermediateRole);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(linkRoot);
        db.GroupParentChildLinks.Add(linkInter);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        var allowed = await auth.IsAllowedForChildAsync("tmpl-root", new[] { child.Id });
        Assert.True(allowed);
    }

    [Fact]
    public async Task ChildPerspective_UserInChildWithManageProtocols_AncestorParentDoesNotAllowEvaluate_ShouldFail()
    {
        using var db = CreateInMemoryDb();

        var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);

        var root = new Group { Id = Guid.NewGuid(), Name = "RootParent", Roles = new List<GroupRole>() };
        var rootRole = new GroupRole { Id = Guid.NewGuid(), Name = "RootRole", Group = root, GroupId = root.Id, Permissions = new List<GroupPermission>() };
        root.Roles.Add(rootRole);

        var intermediate = new Group { Id = Guid.NewGuid(), Name = "IntermediateParent", Roles = new List<GroupRole>() };
        var intermediateRole = new GroupRole { Id = Guid.NewGuid(), Name = "IntermediateRole", Group = intermediate, GroupId = intermediate.Id, Permissions = new List<GroupPermission>() };
        intermediate.Roles.Add(intermediateRole);

        var child = new Group { Id = Guid.NewGuid(), Name = "Child-Deep", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "Child-Deep-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        childRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols));
        child.Roles.Add(childRole);

        var linkRoot = new API.Data.GroupParentChildLink { ParentId = root.Id, Parent = root, ChildId = intermediate.Id, Child = intermediate, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-root" }, AllowedTemplateIdsToView = new List<string>() };
        var linkInter = new API.Data.GroupParentChildLink { ParentId = intermediate.Id, Parent = intermediate, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };

        root.Children = new List<API.Data.GroupParentChildLink>{ linkRoot };
        intermediate.Parents = new List<API.Data.GroupParentChildLink>{ linkRoot };
        intermediate.Children = new List<API.Data.GroupParentChildLink>{ linkInter };
        child.Parents = new List<API.Data.GroupParentChildLink>{ linkInter };

        var roles = user.GroupRoles.ToList();
        roles.Add(childRole);
        user.GroupRoles = roles;

        db.Groups.Add(root);
        db.Groups.Add(intermediate);
        db.Groups.Add(child);
        db.GroupRoles.Add(rootRole);
        db.GroupRoles.Add(intermediateRole);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(linkRoot);
        db.GroupParentChildLinks.Add(linkInter);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        var allowed = await auth.IsAllowedForChildAsync("tmpl-root", new[] { child.Id });
        Assert.False(allowed);
    }

    [Fact]
    public async Task ChildPerspective_UserInChildWithoutManageProtocols_ParentAllowsEvaluate_ShouldFail()
    {
        using var db = CreateInMemoryDb();

        var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent-Neg", Roles = new List<GroupRole>() };
        var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentNeg-Role", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
        parent.Roles.Add(parentRole);

        var child = new Group { Id = Guid.NewGuid(), Name = "Child-Neg", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildNeg-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        // Without ManageProtocols
        child.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink
        {
            ParentId = parent.Id,
            Parent = parent,
            ChildId = child.Id,
            Child = child,
            AllowedTemplateIdsToEvaluate = new List<string> { "tmpl-neg" },
            AllowedTemplateIdsToView = new List<string>()
        };

        parent.Children = new List<API.Data.GroupParentChildLink> { link };
        child.Parents = new List<API.Data.GroupParentChildLink> { link };

        var roles = user.GroupRoles.ToList();
        roles.Add(childRole);
        user.GroupRoles = roles;

        db.Groups.Add(parent);
        db.Groups.Add(child);
        db.GroupRoles.Add(parentRole);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        var allowed = await auth.IsAllowedForChildAsync("tmpl-neg", new[] { child.Id });
        Assert.False(allowed);
    }

    [Fact]
    public async Task ChildPerspective_UserInChildWithManageProtocols_ParentViewOnly_ShouldFail()
    {
        using var db = CreateInMemoryDb();

        var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent-ViewOnly", Roles = new List<GroupRole>() };
        var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentViewOnly-Role", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
        parent.Roles.Add(parentRole);

        var child = new Group { Id = Guid.NewGuid(), Name = "Child-ViewOnly", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildViewOnly-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        childRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols));
        child.Roles.Add(childRole);

        // Only for viewing, not for evaluating
        var link = new API.Data.GroupParentChildLink
        {
            ParentId = parent.Id,
            Parent = parent,
            ChildId = child.Id,
            Child = child,
            AllowedTemplateIdsToView = new List<string> { "tmpl-view" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };

        parent.Children = new List<API.Data.GroupParentChildLink> { link };
        child.Parents = new List<API.Data.GroupParentChildLink> { link };

        var roles = user.GroupRoles.ToList();
        roles.Add(childRole);
        user.GroupRoles = roles;

        db.Groups.Add(parent);
        db.Groups.Add(child);
        db.GroupRoles.Add(parentRole);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var svc = new EvaluationAuthorizationService(db);
        var auth = await svc.BuildForUserAsync(user);

        var allowed = await auth.IsAllowedForChildAsync("tmpl-view", new[] { child.Id });
        Assert.False(allowed);
    }

    [Fact]
    public async Task Controller_ChildPerspective_ParentDelegatesAndLocalTemplates_ShouldAllow()
    {
        using var db = CreateInMemoryDb();

        var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent-Ctrl", Roles = new List<GroupRole>() };
        var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentCtrl-Role", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
        parent.Roles.Add(parentRole);

        var child = new Group { Id = Guid.NewGuid(), Name = "Child-Ctrl", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildCtrl-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        childRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols));
        child.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink
        {
            ParentId = parent.Id,
            Parent = parent,
            ChildId = child.Id,
            Child = child,
            AllowedTemplateIdsToEvaluate = new List<string> { "tmpl-parent" },
            AllowedTemplateIdsToView = new List<string>()
        };

        parent.Children = new List<API.Data.GroupParentChildLink> { link };
        child.Parents = new List<API.Data.GroupParentChildLink> { link };

        var roles = user.GroupRoles.ToList();
        roles.Add(childRole);
        user.GroupRoles = roles;

        db.Groups.Add(parent);
        db.Groups.Add(child);
        db.GroupRoles.Add(parentRole);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var response = Substitute.For<ISearchResponse<ProtocolOwner>>();
        var protoA = new ProtocolOwner { Id = "p-child-parent", userID = Guid.NewGuid().ToString(), groupID = new List<string>{ child.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-parent", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var protoB = new ProtocolOwner { Id = "p-child-local", userID = Guid.NewGuid().ToString(), groupID = new List<string>{ child.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-local", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };

        var hitA = Substitute.For<IHit<ProtocolOwner>>();
        hitA.Id.Returns(protoA.Id);
        hitA.Source.Returns(protoA);
        var hitB = Substitute.For<IHit<ProtocolOwner>>();
        hitB.Id.Returns(protoB.Id);
        hitB.Source.Returns(protoB);

        response.IsValid.Returns(true);
        response.Documents.Returns(new List<ProtocolOwner>{ protoA, protoB });
        response.Hits.Returns(new List<IHit<ProtocolOwner>>{ hitA, hitB });

        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(response));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };

        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Equal(2, list.Count);
        Assert.Contains(list, p => p.Id == "p-child-parent");
        Assert.Contains(list, p => p.Id == "p-child-local");
    }

    [Fact]
    public async Task Controller_ChildPerspective_ParentAllowsEvaluate_ShouldAllow()
    {
        using var db = CreateInMemoryDb();

        var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);
        var parent = new Group { Id = Guid.NewGuid(), Name = "P-ctrl-1", Roles = new List<GroupRole>() };
        var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "P-ctrl-1-Role", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
        parent.Roles.Add(parentRole);

        var child = new Group { Id = Guid.NewGuid(), Name = "C-ctrl-1", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "C-ctrl-1-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        childRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols));
        child.Roles.Add(childRole);

        var link = new API.Data.GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-child" }, AllowedTemplateIdsToView = new List<string>() };
        parent.Children = new List<API.Data.GroupParentChildLink>{ link };
        child.Parents = new List<API.Data.GroupParentChildLink>{ link };

        var roles = user.GroupRoles.ToList(); roles.Add(childRole); user.GroupRoles = roles;
        db.Groups.Add(parent); db.Groups.Add(child); db.GroupRoles.Add(parentRole); db.GroupRoles.Add(childRole); db.GroupParentChildLinks.Add(link); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var resp = Substitute.For<ISearchResponse<ProtocolOwner>>();
        var proto = new ProtocolOwner { Id = "pc-1", userID = Guid.NewGuid().ToString(), groupID = new List<string>{ child.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-child", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var hit = Substitute.For<IHit<ProtocolOwner>>(); hit.Id.Returns(proto.Id); hit.Source.Returns(proto);
        resp.IsValid.Returns(true); resp.Documents.Returns(new List<ProtocolOwner>{ proto }); resp.Hits.Returns(new List<IHit<ProtocolOwner>>{ hit });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(resp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(list);
        Assert.Equal("pc-1", list.First().Id);
    }

    [Fact]
    public async Task Controller_ChildPerspective_MultipleParentsAllow_ShouldAllow()
    {
        using var db = CreateInMemoryDb();
        var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);

        var pA = new Group { Id = Guid.NewGuid(), Name = "PA", Roles = new List<GroupRole>() };
        var pAR = new GroupRole { Id = Guid.NewGuid(), Name = "PA-R", Group = pA, GroupId = pA.Id, Permissions = new List<GroupPermission>() }; pA.Roles.Add(pAR);
        var pB = new Group { Id = Guid.NewGuid(), Name = "PB", Roles = new List<GroupRole>() };
        var pBR = new GroupRole { Id = Guid.NewGuid(), Name = "PB-R", Group = pB, GroupId = pB.Id, Permissions = new List<GroupPermission>() }; pB.Roles.Add(pBR);

        var child = new Group { Id = Guid.NewGuid(), Name = "C-Multi", Roles = new List<GroupRole>() };
        var cR = new GroupRole { Id = Guid.NewGuid(), Name = "C-Multi-R", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() }; cR.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols)); child.Roles.Add(cR);

        var lA = new API.Data.GroupParentChildLink { ParentId = pA.Id, Parent = pA, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-shared" }, AllowedTemplateIdsToView = new List<string>() };
        var lB = new API.Data.GroupParentChildLink { ParentId = pB.Id, Parent = pB, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-shared1" }, AllowedTemplateIdsToView = new List<string>() };
        pA.Children = new List<API.Data.GroupParentChildLink>{ lA }; pB.Children = new List<API.Data.GroupParentChildLink>{ lB }; child.Parents = new List<API.Data.GroupParentChildLink>{ lA, lB };

        var roles = user.GroupRoles.ToList(); roles.Add(cR); user.GroupRoles = roles;
        db.Groups.AddRange(pA, pB, child); db.GroupRoles.AddRange(pAR, pBR, cR); db.GroupParentChildLinks.AddRange(lA, lB); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>(); var osClient = Substitute.For<IOpenSearchClient>(); var minio = Substitute.For<IMinioClient>(); var mediator = Substitute.For<IMediator>(); minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var resp = Substitute.For<ISearchResponse<ProtocolOwner>>();
        var a = new ProtocolOwner { Id = "mp-a", userID = Guid.NewGuid().ToString(), groupID = new List<string>{ child.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-shared", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var b = new ProtocolOwner { Id = "mp-b", userID = Guid.NewGuid().ToString(), groupID = new List<string>{ child.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-shared1", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var ha = Substitute.For<IHit<ProtocolOwner>>(); ha.Id.Returns(a.Id); ha.Source.Returns(a);
        var hb = Substitute.For<IHit<ProtocolOwner>>(); hb.Id.Returns(b.Id); hb.Source.Returns(b);
        resp.IsValid.Returns(true); resp.Documents.Returns(new List<ProtocolOwner>{ a, b }); resp.Hits.Returns(new List<IHit<ProtocolOwner>>{ ha, hb });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(resp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        var ok = Assert.IsType<OkObjectResult>(action.Result); var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Equal(2, list.Count);
        Assert.Contains(list, p => p.Id == "mp-a"); Assert.Contains(list, p => p.Id == "mp-b");
    }

    [Fact]
    public async Task Controller_ChildPerspective_AncestorParentAllowsEvaluate_ShouldAllow()
    {
        using var db = CreateInMemoryDb(); var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);
        var root = new Group { Id = Guid.NewGuid(), Name = "Root", Roles = new List<GroupRole>() }; var rRole = new GroupRole { Id = Guid.NewGuid(), Name = "RRole", Group = root, GroupId = root.Id, Permissions = new List<GroupPermission>() }; root.Roles.Add(rRole);
        var inter = new Group { Id = Guid.NewGuid(), Name = "Inter", Roles = new List<GroupRole>() }; var iRole = new GroupRole { Id = Guid.NewGuid(), Name = "IRole", Group = inter, GroupId = inter.Id, Permissions = new List<GroupPermission>() }; inter.Roles.Add(iRole);
        var child = new Group { Id = Guid.NewGuid(), Name = "ChildD", Roles = new List<GroupRole>() }; var cRole = new GroupRole { Id = Guid.NewGuid(), Name = "C-RoleD", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() }; cRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols)); child.Roles.Add(cRole);
        var lRoot = new API.Data.GroupParentChildLink { ParentId = root.Id, Parent = root, ChildId = inter.Id, Child = inter, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-root" }, AllowedTemplateIdsToView = new List<string>() };
        var lInter = new API.Data.GroupParentChildLink { ParentId = inter.Id, Parent = inter, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-root" }, AllowedTemplateIdsToView = new List<string>() };
        root.Children = new List<API.Data.GroupParentChildLink>{ lRoot }; inter.Parents = new List<API.Data.GroupParentChildLink>{ lRoot }; inter.Children = new List<API.Data.GroupParentChildLink>{ lInter }; child.Parents = new List<API.Data.GroupParentChildLink>{ lInter };
        var roles = user.GroupRoles.ToList(); roles.Add(cRole); user.GroupRoles = roles;
        db.Groups.AddRange(root, inter, child); db.GroupRoles.AddRange(rRole, iRole, cRole); db.GroupParentChildLinks.AddRange(lRoot, lInter); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>(); var osClient = Substitute.For<IOpenSearchClient>(); var minio = Substitute.For<IMinioClient>(); var mediator = Substitute.For<IMediator>(); minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));
        var resp = Substitute.For<ISearchResponse<ProtocolOwner>>(); var proto = new ProtocolOwner { Id = "anc-1", userID = Guid.NewGuid().ToString(), groupID = new List<string>{ child.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-root", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var hit = Substitute.For<IHit<ProtocolOwner>>(); hit.Id.Returns(proto.Id); hit.Source.Returns(proto); resp.IsValid.Returns(true); resp.Documents.Returns(new List<ProtocolOwner>{ proto }); resp.Hits.Returns(new List<IHit<ProtocolOwner>>{ hit });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(resp));
        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        var ok = Assert.IsType<OkObjectResult>(action.Result); var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(list); Assert.Equal("anc-1", list.First().Id);
    }

    [Fact]
    public async Task Controller_ChildPerspective_AncestorParentDoesNotAllowEvaluate_ShouldFail()
    {
        using var db = CreateInMemoryDb(); var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);
        var root = new Group { Id = Guid.NewGuid(), Name = "RootF", Roles = new List<GroupRole>() }; var rRole = new GroupRole { Id = Guid.NewGuid(), Name = "RRoleF", Group = root, GroupId = root.Id, Permissions = new List<GroupPermission>() }; root.Roles.Add(rRole);
        var inter = new Group { Id = Guid.NewGuid(), Name = "InterF", Roles = new List<GroupRole>() }; var iRole = new GroupRole { Id = Guid.NewGuid(), Name = "IRoleF", Group = inter, GroupId = inter.Id, Permissions = new List<GroupPermission>() }; inter.Roles.Add(iRole);
        var child = new Group { Id = Guid.NewGuid(), Name = "ChildF", Roles = new List<GroupRole>() }; var cRole = new GroupRole { Id = Guid.NewGuid(), Name = "C-RoleF", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() }; cRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols)); child.Roles.Add(cRole);
        var lRoot = new API.Data.GroupParentChildLink { ParentId = root.Id, Parent = root, ChildId = inter.Id, Child = inter, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-root" }, AllowedTemplateIdsToView = new List<string>() };
        var lInter = new API.Data.GroupParentChildLink { ParentId = inter.Id, Parent = inter, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };
        root.Children = new List<API.Data.GroupParentChildLink>{ lRoot }; inter.Parents = new List<API.Data.GroupParentChildLink>{ lRoot }; inter.Children = new List<API.Data.GroupParentChildLink>{ lInter }; child.Parents = new List<API.Data.GroupParentChildLink>{ lInter };
        var roles = user.GroupRoles.ToList(); roles.Add(cRole); user.GroupRoles = roles;
        db.Groups.AddRange(root, inter, child); db.GroupRoles.AddRange(rRole, iRole, cRole); db.GroupParentChildLinks.AddRange(lRoot, lInter); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>(); var osClient = Substitute.For<IOpenSearchClient>(); var minio = Substitute.For<IMinioClient>(); var mediator = Substitute.For<IMediator>(); minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));
        var empty = Substitute.For<ISearchResponse<ProtocolOwner>>(); empty.IsValid.Returns(true); empty.Documents.Returns(new List<ProtocolOwner>()); empty.Hits.Returns(new List<IHit<ProtocolOwner>>());
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(empty));
        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        Assert.IsType<NotFoundResult>(action.Result);
    }

    [Fact]
    public async Task Controller_ChildPerspective_UserInChildWithoutManageProtocols_ParentAllowsEvaluate_ShouldFail()
    {
        using var db = CreateInMemoryDb(); var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);
        var parent = new Group { Id = Guid.NewGuid(), Name = "P-neg", Roles = new List<GroupRole>() }; var pR = new GroupRole { Id = Guid.NewGuid(), Name = "P-neg-role", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() }; parent.Roles.Add(pR);
        var child = new Group { Id = Guid.NewGuid(), Name = "C-neg", Roles = new List<GroupRole>() }; var cR = new GroupRole { Id = Guid.NewGuid(), Name = "C-neg-role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() }; child.Roles.Add(cR);
        var link = new API.Data.GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>{ "tmpl-neg" }, AllowedTemplateIdsToView = new List<string>() };
        parent.Children = new List<API.Data.GroupParentChildLink>{ link }; child.Parents = new List<API.Data.GroupParentChildLink>{ link };
        // Without ManageProtocols
        var roles = user.GroupRoles.ToList(); roles.Add(cR); user.GroupRoles = roles;
        db.Groups.Add(parent); db.Groups.Add(child); db.GroupRoles.Add(pR); db.GroupRoles.Add(cR); db.GroupParentChildLinks.Add(link); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>(); var osClient = Substitute.For<IOpenSearchClient>(); var minio = Substitute.For<IMinioClient>(); var mediator = Substitute.For<IMediator>(); minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));
        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        Assert.IsType<ForbidResult>(action.Result);
    }

    [Fact]
    public async Task Controller_ChildPerspective_ParentViewOnly_ShouldFail()
    {
        using var db = CreateInMemoryDb(); var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);
        var parent = new Group { Id = Guid.NewGuid(), Name = "PV", Roles = new List<GroupRole>() }; var pR = new GroupRole { Id = Guid.NewGuid(), Name = "PV-r", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() }; parent.Roles.Add(pR);
        var child = new Group { Id = Guid.NewGuid(), Name = "CV", Roles = new List<GroupRole>() }; var cR = new GroupRole { Id = Guid.NewGuid(), Name = "CV-r", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() }; cR.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols)); child.Roles.Add(cR);
        var link = new API.Data.GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child, AllowedTemplateIdsToView = new List<string>{ "tmpl-view" }, AllowedTemplateIdsToEvaluate = new List<string>() };
        parent.Children = new List<API.Data.GroupParentChildLink>{ link }; child.Parents = new List<API.Data.GroupParentChildLink>{ link };
        var roles = user.GroupRoles.ToList(); roles.Add(cR); user.GroupRoles = roles;
        db.Groups.Add(parent); db.Groups.Add(child); db.GroupRoles.Add(pR); db.GroupRoles.Add(cR); db.GroupParentChildLinks.Add(link); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>(); var osClient = Substitute.For<IOpenSearchClient>(); var minio = Substitute.For<IMinioClient>(); var mediator = Substitute.For<IMediator>(); minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));
        var empty = Substitute.For<ISearchResponse<ProtocolOwner>>(); empty.IsValid.Returns(true); empty.Documents.Returns(new List<ProtocolOwner>()); empty.Hits.Returns(new List<IHit<ProtocolOwner>>());
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(empty));
        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        Assert.IsType<NotFoundResult>(action.Result);
    }

    [Fact]
    public async Task Controller_ChildPerspective_ParentDoesNotDelegate_ShouldFail()
    {
        using var db = CreateInMemoryDb();
        var (user, _) = SeedUserWithGroup(db, withManageProtocols: false);

        var parent = new Group { Id = Guid.NewGuid(), Name = "P-no-delegate", Roles = new List<GroupRole>() };
        var pRole = new GroupRole { Id = Guid.NewGuid(), Name = "P-no-delegate-role", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
        parent.Roles.Add(pRole);

        var child = new Group { Id = Guid.NewGuid(), Name = "C-no-delegate", Roles = new List<GroupRole>() };
        var cRole = new GroupRole { Id = Guid.NewGuid(), Name = "C-no-delegate-role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        cRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols));
        child.Roles.Add(cRole);

        // Without a template that can be evaluated
        var link = new API.Data.GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };
        parent.Children = new List<API.Data.GroupParentChildLink>{ link };
        child.Parents = new List<API.Data.GroupParentChildLink>{ link };

        var roles = user.GroupRoles.ToList(); roles.Add(cRole); user.GroupRoles = roles;

        db.Groups.Add(parent); db.Groups.Add(child); db.GroupRoles.Add(pRole); db.GroupRoles.Add(cRole); db.GroupParentChildLinks.Add(link); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var empty = Substitute.For<ISearchResponse<ProtocolOwner>>(); empty.IsValid.Returns(true); empty.Documents.Returns(new List<ProtocolOwner>()); empty.Hits.Returns(new List<IHit<ProtocolOwner>>());
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(empty));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.GetEvaluationProtocolsWithState(ProtocolState.InApproval, CancellationToken.None, markAsDraft: false, page: 0);
        Assert.IsType<NotFoundResult>(action.Result);
    }

    // The user has ManageChildGroupProtocols in the parent group and is also a member of the subgroup.
    // The rights in the subgroup must not matter. The rights of an app role count in every group of the user.
    [Theory]
    [InlineData(false, false)] // Subgroup without rights
    [InlineData(true, false)]  // Subgroup with ManageChildGroupProtocols, but without ManageProtocols
    [InlineData(false, true)]  // Subgroup without rights, app role with ManageChildGroupProtocols
    public async Task ParentPerspective_UserAlsoMemberOfChild_ChildStillEvaluable(bool childRoleHasManageChild, bool appRoleHasManageChild)
    {
        using var db = CreateInMemoryDb();

        var (user, parentGroup) = SeedUserWithGroup(db, withManageProtocols: false);
        parentGroup.Roles.First().Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols));
        if (appRoleHasManageChild)
        {
            var appRole = new ApplicationRole
            {
                Id = Guid.NewGuid(),
                Name = "admin",
                Permissions = new List<ApplicationPermission> { new(PermissionIdentifiers.ManageChildGroupProtocols) }
            };
            db.Set<ApplicationRole>().Add(appRole);
            user.AppRoles = new List<ApplicationRole> { appRole };
        }

        var child = new Group { Id = Guid.NewGuid(), Name = "Child-Member", Roles = new List<GroupRole>() };
        var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "Child-Member-Role", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
        if (childRoleHasManageChild)
        {
            childRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols));
        }
        child.Roles.Add(childRole);
        childRole.RoleUserMembers.Add(user);
        user.GroupRoles = user.GroupRoles.Append(childRole).ToList();

        var link = new API.Data.GroupParentChildLink
        {
            ParentId = parentGroup.Id,
            Parent = parentGroup,
            ChildId = child.Id,
            Child = child,
            AllowedTemplateIdsToView = new List<string> { "tmpl-member" },
            AllowedTemplateIdsToEvaluate = new List<string>()
        };
        parentGroup.Children = new List<API.Data.GroupParentChildLink> { link };
        child.Parents = new List<API.Data.GroupParentChildLink> { link };

        db.Groups.Add(child);
        db.GroupRoles.Add(childRole);
        db.GroupParentChildLinks.Add(link);
        db.SaveChanges();

        var auth = await new EvaluationAuthorizationService(db).BuildForUserAsync(user);

        Assert.True(await auth.IsAllowedAsync("tmpl-member", new[] { child.Id }));
    }

}
