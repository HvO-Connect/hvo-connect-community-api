using System.Security.Claims;
using API.Controllers;
using API.Data;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace API.Tests.GroupTests;

// The user may edit the parent group. The subgroup has no parent yet.
public sealed class UnitTestAttachExistingGroup : IDisposable
{
    private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly UserEntity _user = CreateUser("user");
    private readonly UserEntity _otherUser = CreateUser("other");
    private readonly Group _parent;
    private readonly Group _child;

    public UnitTestAttachExistingGroup()
    {
        _parent = new Group { Id = Guid.NewGuid(), Name = "Parent", UserOwnerId = _otherUser.Id };
        _child = new Group { Id = Guid.NewGuid(), Name = "Child", UserOwnerId = _otherUser.Id };
        _db.UserEntities.AddRange(_user, _otherUser);
        _db.Groups.AddRange(_parent, _child);
        AddToGroup(_user, _parent, PermissionIdentifiers.EditHierarchy);
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task ForeignGroup_IsForbidden()
    {
        await AssertForbidden();
    }

    [Fact]
    public async Task GroupWithPlainMembership_IsForbidden()
    {
        AddToGroup(_user, _child);

        await AssertForbidden();
    }

    [Fact]
    public async Task GroupWithEditPermission_IsAttached()
    {
        AddToGroup(_user, _child, PermissionIdentifiers.EditHierarchy);

        await AssertAttached();
    }

    [Fact]
    public async Task OwnNewGroupWithoutMembers_IsAttached()
    {
        _child.UserOwnerId = _user.Id;

        await AssertAttached();
    }

    [Fact]
    public async Task OwnGroupWithOtherMembers_IsForbidden()
    {
        _child.UserOwnerId = _user.Id;
        AddToGroup(_otherUser, _child);

        await AssertForbidden();
    }

    [Fact]
    public async Task OwnGroupWithFormerMember_IsForbidden()
    {
        _child.UserOwnerId = _user.Id;
        _otherUser.IsNotListedInAuthProviderAnymore = true;
        AddToGroup(_otherUser, _child);

        await AssertForbidden();
    }

    [Fact]
    public async Task AdminForAllGroups_CanAttachAnyGroup()
    {
        _user.AppRoles = new List<ApplicationRole> { new ApplicationRole { Id = Guid.NewGuid(), Name = "Admin", Permissions = [new ApplicationPermission(PermissionIdentifiers.EditHierarchy)] } };

        await AssertAttached();
    }

    private async Task AssertForbidden()
    {
        Assert.IsType<ForbidHttpResult>(await Attach());
        Assert.Empty(_db.GroupParentChildLinks);
    }

    private async Task AssertAttached()
    {
        Assert.IsNotType<ForbidHttpResult>(await Attach());
        var link = Assert.Single(_db.GroupParentChildLinks);
        Assert.Equal((_parent.Id, _child.Id), (link.ParentId, link.ChildId));
    }

    private async Task<IResult> Attach()
    {
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, _user.Id.ToString())], "TestAuth"));
        var controller = new GroupController(NullLogger<ProtocolController>.Instance, _db, new ConfigurationBuilder().Build())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };

        return (await controller.AddExistingChildToParent(_parent.Id, _child.Id)).Result;
    }

    private void AddToGroup(UserEntity user, Group group, params string[] permissions)
    {
        var role = new GroupRole
        {
            Id = Guid.NewGuid(),
            Name = "Role",
            GroupId = group.Id,
            Permissions = permissions.Select(permission => new GroupPermission(permission)).ToList()
        };
        role.RoleUserMembers.Add(user);
        _db.GroupRoles.Add(role);
    }

    private static UserEntity CreateUser(string name) => new()
    {
        Id = Guid.NewGuid(),
        AuthProvider = "test",
        AuthProviderUserId = name,
        Name = name,
        OwnedGroups = [],
        AppRoles = new List<ApplicationRole>(),
        GroupRoles = new List<GroupRole>()
    };
}
