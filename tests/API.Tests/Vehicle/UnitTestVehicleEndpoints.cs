using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using API.Controllers;
using API.Controllers.RequestTypes;
using API.Data;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace API.Tests.VehicleTests;

public class UnitTestVehicleEndpoints
{
    private static ApplicationDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options);
    }

    private static DefaultHttpContext CreateHttpContextFor(UserEntity user)
    {
        var http = new DefaultHttpContext();
        http.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())
        }, "TestAuth"));
        return http;
    }

    private static VehicleController CreateController(ApplicationDbContext db, UserEntity user) =>
        new(NullLogger<VehicleController>.Instance, db)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

    private static (Group group, UserEntity manager) SeedGroupWithManager(ApplicationDbContext db, string suffix)
    {
        var group = new Group { Id = Guid.NewGuid(), Name = $"G-{suffix}", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Manager", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageVehicles));
        group.Roles.Add(role);

        var manager = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = $"manager-{suffix}", Name = "Manager", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(manager);

        db.Groups.Add(group);
        db.GroupRoles.Add(role);
        db.UserEntities.Add(manager);
        db.SaveChanges();

        return (group, manager);
    }

    [Fact]
    public async Task CreateVehicle_CreatesVehicle_WhenUserHasManageVehicles()
    {
        using var db = CreateInMemoryDb();
        var (group, manager) = SeedGroupWithManager(db, "create-ok");

        var controller = CreateController(db, manager);
        var request = new CreateVehicleRequest("1/83-1", "RT MH 1234", null, 1000);

        var result = await controller.CreateVehicle(group.Id, request);

        var ok = Assert.IsType<Ok<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>(result.Result);
        Assert.Equal("1/83-1", ok.Value!.Fahrzeugkennung);
        Assert.Equal("RT MH 1234", ok.Value.Kennzeichen);
        Assert.Equal(1000, ok.Value.CurrentOdometerKm);

        var stored = db.Vehicles.Single();
        Assert.Equal(group.Id, stored.GroupId);
        Assert.Equal(1000, stored.InitialOdometerKm);
        Assert.Equal(1000, stored.CurrentOdometerKm);
        Assert.True(stored.IsAvailable);
        Assert.False(stored.IsArchived);
    }

    [Fact]
    public async Task CreateVehicle_Forbidden_WhenUserLacksManageVehicles()
    {
        using var db = CreateInMemoryDb();
        var group = new Group { Id = Guid.NewGuid(), Name = "G-create-no", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "NoRights", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        group.Roles.Add(role);
        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "no-rights", Name = "U", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);
        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

        var controller = CreateController(db, user);
        var result = await controller.CreateVehicle(group.Id, new CreateVehicleRequest("1/83-1", "RT MH 1234", null, null));

        Assert.IsType<ForbidHttpResult>(result.Result);
        Assert.Empty(db.Vehicles);
    }

    [Fact]
    public async Task CreateVehicle_BadRequest_WhenKennzeichenMissing()
    {
        using var db = CreateInMemoryDb();
        var (group, manager) = SeedGroupWithManager(db, "no-kennzeichen");

        var controller = CreateController(db, manager);
        var result = await controller.CreateVehicle(group.Id, new CreateVehicleRequest("1/83-1", "", null, null));

        Assert.IsType<BadRequest<string>>(result.Result);
        Assert.Empty(db.Vehicles);
    }

    [Fact]
    public async Task GetVehiclesForGroup_Forbidden_ForWriteProtocolsOnlyUser_NoManageVehicles()
    {
        // WriteProtocols alone is not enough to manage vehicles.
        using var db = CreateInMemoryDb();
        var group = new Group { Id = Guid.NewGuid(), Name = "G-picker", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Filler", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        group.Roles.Add(role);
        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "filler", Name = "U", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);
        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

        var controller = CreateController(db, user);
        var result = await controller.GetVehiclesForGroup(group.Id);

        Assert.IsType<ForbidHttpResult>(result.Result);
    }

    [Fact]
    public async Task GetVehiclesForGroupPicker_HidesUnavailableAndArchived()
    {
        using var db = CreateInMemoryDb();
        var group = new Group { Id = Guid.NewGuid(), Name = "G-picker", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Filler", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        group.Roles.Add(role);
        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "filler", Name = "U", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        var available = new Vehicle { Id = Guid.NewGuid(), GroupId = group.Id, Fahrzeugkennung = "A", Kennzeichen = "K-A", IsAvailable = true, IsArchived = false };
        var unavailable = new Vehicle { Id = Guid.NewGuid(), GroupId = group.Id, Fahrzeugkennung = "B", Kennzeichen = "K-B", IsAvailable = false, IsArchived = false };
        var archived = new Vehicle { Id = Guid.NewGuid(), GroupId = group.Id, Fahrzeugkennung = "C", Kennzeichen = "K-C", IsAvailable = true, IsArchived = true };

        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user);
        db.Vehicles.AddRange(available, unavailable, archived);
        db.SaveChanges();

        var controller = CreateController(db, user);
        var result = await controller.GetVehiclesForGroupPicker(group.Id);

        var ok = Assert.IsType<Ok<IEnumerable<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>>(result.Result);
        var ids = ok.Value!.Select(v => v.Id).ToList();
        Assert.Single(ids);
        Assert.Contains(available.Id, ids);
    }

    [Fact]
    public async Task GetVehiclesForGroup_ShowsUnavailableButNeverArchived_ForManager()
    {
        using var db = CreateInMemoryDb();
        var (group, manager) = SeedGroupWithManager(db, "manager-view");

        var unavailable = new Vehicle { Id = Guid.NewGuid(), GroupId = group.Id, Fahrzeugkennung = "B", Kennzeichen = "K-B", IsAvailable = false, IsArchived = false };
        var archived = new Vehicle { Id = Guid.NewGuid(), GroupId = group.Id, Fahrzeugkennung = "C", Kennzeichen = "K-C", IsAvailable = true, IsArchived = true };
        db.Vehicles.AddRange(unavailable, archived);
        db.SaveChanges();

        var controller = CreateController(db, manager);
        var result = await controller.GetVehiclesForGroup(group.Id);

        var ok = Assert.IsType<Ok<IEnumerable<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>>(result.Result);
        var ids = ok.Value!.Select(v => v.Id).ToList();
        Assert.Single(ids);
        Assert.Contains(unavailable.Id, ids); // Managers also see unavailable vehicles
        Assert.DoesNotContain(archived.Id, ids); // Nobody sees archived vehicles
    }

    [Fact]
    public async Task GetVehiclesForGroup_Forbidden_WhenUserHasNeitherPermission()
    {
        using var db = CreateInMemoryDb();
        var group = new Group { Id = Guid.NewGuid(), Name = "G-none", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Nobody", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        group.Roles.Add(role);
        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "nobody", Name = "U", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);
        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

        var controller = CreateController(db, user);
        var result = await controller.GetVehiclesForGroup(group.Id);

        Assert.IsType<ForbidHttpResult>(result.Result);
    }

    [Fact]
    public async Task GetVehiclesForGroup_ManageVehicles_InheritedFromParentGroup_ViaEditHierarchy()
    {
        // ManageVehicles in a parent group with EditHierarchy is also enough.
        using var db = CreateInMemoryDb();

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };

        var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentManager", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageVehicles));
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
        parent.Roles.Add(parentRole);

        var link = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child };
        parent.Children.Add(link);
        child.Parents.Add(link);

        var manager = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "parent-manager", Name = "PM", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRole } };
        parentRole.RoleUserMembers.Add(manager);

        var childVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = child.Id, Fahrzeugkennung = "Child-1", Kennzeichen = "K-1", IsAvailable = false };

        db.Groups.AddRange(parent, child);
        db.GroupRoles.Add(parentRole);
        db.UserEntities.Add(manager);
        db.GroupParentChildLinks.Add(link);
        db.Vehicles.Add(childVehicle);
        db.SaveChanges();

        var controller = CreateController(db, manager);
        var result = await controller.GetVehiclesForGroup(child.Id);

        var ok = Assert.IsType<Ok<IEnumerable<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>>(result.Result);
        Assert.Single(ok.Value!, v => v.Id == childVehicle.Id);
    }

    [Fact]
    public async Task GetVehiclesForGroup_NeverIncludesSharedAncestorVehicle_EvenWhenCallerManagesBothLevels()
    {
        // Shared vehicles are only managed in their own group, even if the user manages both groups.
        using var db = CreateInMemoryDb();

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };
        var link = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child };
        parent.Children.Add(link);
        child.Parents.Add(link);

        var topManagerRole = new GroupRole { Id = Guid.NewGuid(), Name = "TopManager", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        topManagerRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageVehicles));
        topManagerRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
        parent.Roles.Add(topManagerRole);
        var topManager = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "top-manager", Name = "TM", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { topManagerRole } };
        topManagerRole.RoleUserMembers.Add(topManager);

        var childVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = child.Id, Fahrzeugkennung = "Own", Kennzeichen = "K-Own" };
        var sharedFromParent = new Vehicle { Id = Guid.NewGuid(), GroupId = parent.Id, Fahrzeugkennung = "Shared", Kennzeichen = "K-Shared", IsSharedWithSubgroups = true };

        db.Groups.AddRange(parent, child);
        db.GroupRoles.Add(topManagerRole);
        db.UserEntities.Add(topManager);
        db.GroupParentChildLinks.Add(link);
        db.Vehicles.AddRange(childVehicle, sharedFromParent);
        db.SaveChanges();

        var controller = CreateController(db, topManager);
        var result = await controller.GetVehiclesForGroup(child.Id);

        var ok = Assert.IsType<Ok<IEnumerable<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>>(result.Result);
        Assert.Single(ok.Value!, v => v.Id == childVehicle.Id);
        Assert.DoesNotContain(ok.Value!, v => v.Id == sharedFromParent.Id); // Belongs to the parent group
    }

    [Fact]
    public async Task GetVehiclesForGroupPicker_IncludesSharedVehicle_FromGrandparentGroup()
    {
        // Vehicles of all parent groups are visible, not only of the nearest one.
        using var db = CreateInMemoryDb();

        var grandparent = new Group { Id = Guid.NewGuid(), Name = "Grandparent", Roles = new List<GroupRole>() };
        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };

        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Filler", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        child.Roles.Add(role);

        var linkGpToP = new GroupParentChildLink { ParentId = grandparent.Id, Parent = grandparent, ChildId = parent.Id, Child = parent };
        var linkPToC = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child };
        grandparent.Children.Add(linkGpToP);
        parent.Parents.Add(linkGpToP);
        parent.Children.Add(linkPToC);
        child.Parents.Add(linkPToC);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "filler", Name = "U", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        var ownVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = child.Id, Fahrzeugkennung = "Own", Kennzeichen = "K-Own" };
        var sharedFromGrandparent = new Vehicle { Id = Guid.NewGuid(), GroupId = grandparent.Id, Fahrzeugkennung = "Shared", Kennzeichen = "K-Shared", IsSharedWithSubgroups = true };
        var notSharedFromParent = new Vehicle { Id = Guid.NewGuid(), GroupId = parent.Id, Fahrzeugkennung = "NotShared", Kennzeichen = "K-NotShared", IsSharedWithSubgroups = false };

        db.Groups.AddRange(grandparent, parent, child);
        db.GroupRoles.Add(role);
        db.UserEntities.Add(user);
        db.GroupParentChildLinks.AddRange(linkGpToP, linkPToC);
        db.Vehicles.AddRange(ownVehicle, sharedFromGrandparent, notSharedFromParent);
        db.SaveChanges();

        var controller = CreateController(db, user);
        var result = await controller.GetVehiclesForGroupPicker(child.Id);

        var ok = Assert.IsType<Ok<IEnumerable<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>>(result.Result);
        var ids = ok.Value!.Select(v => v.Id).ToList();

        Assert.Equal(2, ids.Count);
        Assert.Contains(ownVehicle.Id, ids);
        Assert.Contains(sharedFromGrandparent.Id, ids);
        Assert.DoesNotContain(notSharedFromParent.Id, ids);
    }

    [Fact]
    public async Task CreateVehicle_PersistsIsSharedWithSubgroups()
    {
        using var db = CreateInMemoryDb();
        var (group, manager) = SeedGroupWithManager(db, "create-shared");

        var controller = CreateController(db, manager);
        var request = new CreateVehicleRequest("1/83-1", "RT MH 1234", null, null, IsSharedWithSubgroups: true);

        var result = await controller.CreateVehicle(group.Id, request);

        var ok = Assert.IsType<Ok<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>(result.Result);
        Assert.True(ok.Value!.IsSharedWithSubgroups);
        Assert.True(db.Vehicles.Single().IsSharedWithSubgroups);
    }

    [Fact]
    public async Task UpdateVehicle_TogglesIsSharedWithSubgroups()
    {
        using var db = CreateInMemoryDb();
        var (group, manager) = SeedGroupWithManager(db, "update-shared");
        var vehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = group.Id, Fahrzeugkennung = "A", Kennzeichen = "K", IsSharedWithSubgroups = false };
        db.Vehicles.Add(vehicle);
        db.SaveChanges();

        var controller = CreateController(db, manager);

        var enableResult = await controller.UpdateVehicle(vehicle.Id, new UpdateVehicleRequest("A", "K", null, null, IsSharedWithSubgroups: true));
        var enableOk = Assert.IsType<Ok<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>(enableResult.Result);
        Assert.True(enableOk.Value!.IsSharedWithSubgroups);
        Assert.True(db.Vehicles.Single().IsSharedWithSubgroups);

        var disableResult = await controller.UpdateVehicle(vehicle.Id, new UpdateVehicleRequest("A", "K", null, null, IsSharedWithSubgroups: false));
        var disableOk = Assert.IsType<Ok<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>(disableResult.Result);
        Assert.False(disableOk.Value!.IsSharedWithSubgroups);
        Assert.False(db.Vehicles.Single().IsSharedWithSubgroups);
    }

    [Fact]
    public async Task GetVehiclesForGroupPicker_DoesNotLeakSharedVehicle_ToUnrelatedSiblingGroup()
    {
        // Vehicles are only shared with subgroups, not with other groups.
        using var db = CreateInMemoryDb();

        var ownerGroup = new Group { Id = Guid.NewGuid(), Name = "Owner", Roles = new List<GroupRole>() };
        var unrelatedGroup = new Group { Id = Guid.NewGuid(), Name = "Unrelated", Roles = new List<GroupRole>() };

        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Filler", Group = unrelatedGroup, GroupId = unrelatedGroup.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        unrelatedGroup.Roles.Add(role);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "unrelated-filler", Name = "U", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        var sharedVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = ownerGroup.Id, Fahrzeugkennung = "Shared", Kennzeichen = "K-Shared", IsSharedWithSubgroups = true };

        db.Groups.AddRange(ownerGroup, unrelatedGroup);
        db.GroupRoles.Add(role);
        db.UserEntities.Add(user);
        db.Vehicles.Add(sharedVehicle);
        db.SaveChanges();

        var controller = CreateController(db, user);
        var result = await controller.GetVehiclesForGroupPicker(unrelatedGroup.Id);

        var ok = Assert.IsType<Ok<IEnumerable<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>>(result.Result);
        Assert.Empty(ok.Value!);
    }

    [Fact]
    public async Task GetVehiclesForGroupPicker_HidesUnavailableSharedAncestorVehicle()
    {
        using var db = CreateInMemoryDb();

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };

        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Filler", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        child.Roles.Add(role);

        var link = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child };
        parent.Children.Add(link);
        child.Parents.Add(link);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "child-filler", Name = "U", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        var unavailableSharedVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = parent.Id, Fahrzeugkennung = "Shared", Kennzeichen = "K-Shared", IsSharedWithSubgroups = true, IsAvailable = false };

        db.Groups.AddRange(parent, child);
        db.GroupRoles.Add(role);
        db.UserEntities.Add(user);
        db.GroupParentChildLinks.Add(link);
        db.Vehicles.Add(unavailableSharedVehicle);
        db.SaveChanges();

        var controller = CreateController(db, user);
        var result = await controller.GetVehiclesForGroupPicker(child.Id);

        var ok = Assert.IsType<Ok<IEnumerable<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>>(result.Result);
        Assert.Empty(ok.Value!); // Unavailable vehicles can't be selected
    }

    [Fact]
    public async Task GetVehicle_Forbidden_ForSharedAncestorVehicle_WithoutGroupIdContext()
    {
        // Without a groupId, shared vehicles are not allowed.
        using var db = CreateInMemoryDb();

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Filler", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        child.Roles.Add(role);
        var link = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child };
        parent.Children.Add(link);
        child.Parents.Add(link);
        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "child-filler", Name = "U", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        var sharedVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = parent.Id, Fahrzeugkennung = "Shared", Kennzeichen = "K-Shared", IsSharedWithSubgroups = true };

        db.Groups.AddRange(parent, child);
        db.GroupRoles.Add(role);
        db.UserEntities.Add(user);
        db.GroupParentChildLinks.Add(link);
        db.Vehicles.Add(sharedVehicle);
        db.SaveChanges();

        var controller = CreateController(db, user);
        var result = await controller.GetVehicle(sharedVehicle.Id); // Without a groupId

        Assert.IsType<ForbidHttpResult>(result.Result);
    }

    [Fact]
    public async Task GetVehicle_Allowed_ForSharedAncestorVehicle_WithAuthorizedGroupIdContext()
    {
        // A selected vehicle of a parent group must also be readable with the groupId.
        using var db = CreateInMemoryDb();

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Filler", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        child.Roles.Add(role);
        var link = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child };
        parent.Children.Add(link);
        child.Parents.Add(link);
        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "child-filler", Name = "U", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        var sharedVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = parent.Id, Fahrzeugkennung = "Shared", Kennzeichen = "K-Shared", IsSharedWithSubgroups = true };

        db.Groups.AddRange(parent, child);
        db.GroupRoles.Add(role);
        db.UserEntities.Add(user);
        db.GroupParentChildLinks.Add(link);
        db.Vehicles.Add(sharedVehicle);
        db.SaveChanges();

        var controller = CreateController(db, user);
        var result = await controller.GetVehicle(sharedVehicle.Id, groupId: child.Id);

        var ok = Assert.IsType<Ok<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>(result.Result);
        Assert.Equal(sharedVehicle.Id, ok.Value!.Id);
    }

    [Fact]
    public async Task GetVehicle_Forbidden_WhenGroupIdContext_IsNotAuthorizedForCaller()
    {
        // The groupId is ignored if the user has no rights in this group.
        using var db = CreateInMemoryDb();

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };
        var link = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child };
        parent.Children.Add(link);
        child.Parents.Add(link);

        var unrelatedGroup = new Group { Id = Guid.NewGuid(), Name = "Unrelated", Roles = new List<GroupRole>() };
        var outsiderRole = new GroupRole { Id = Guid.NewGuid(), Name = "Outsider", Group = unrelatedGroup, GroupId = unrelatedGroup.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        unrelatedGroup.Roles.Add(outsiderRole);
        var outsider = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "outsider", Name = "U", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { outsiderRole } };
        outsiderRole.RoleUserMembers.Add(outsider);

        var sharedVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = parent.Id, Fahrzeugkennung = "Shared", Kennzeichen = "K-Shared", IsSharedWithSubgroups = true };

        db.Groups.AddRange(parent, child, unrelatedGroup);
        db.GroupRoles.Add(outsiderRole);
        db.UserEntities.Add(outsider);
        db.GroupParentChildLinks.Add(link);
        db.Vehicles.Add(sharedVehicle);
        db.SaveChanges();

        var controller = CreateController(db, outsider);
        var result = await controller.GetVehicle(sharedVehicle.Id, groupId: child.Id); // No rights in this group

        Assert.IsType<ForbidHttpResult>(result.Result);
    }

    [Fact]
    public async Task ArchiveVehicle_SetsIsArchived_WhenAuthorized()
    {
        using var db = CreateInMemoryDb();
        var (group, manager) = SeedGroupWithManager(db, "archive");
        var vehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = group.Id, Fahrzeugkennung = "A", Kennzeichen = "K" };
        db.Vehicles.Add(vehicle);
        db.SaveChanges();

        var controller = CreateController(db, manager);
        var result = await controller.ArchiveVehicle(vehicle.Id);

        var ok = Assert.IsType<Ok<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>(result.Result);
        Assert.True(ok.Value!.IsArchived);
        Assert.True(db.Vehicles.Single().IsArchived);
    }

    [Fact]
    public async Task SetVehicleUnavailable_Then_SetVehicleAvailable_RoundTrips()
    {
        using var db = CreateInMemoryDb();
        var (group, manager) = SeedGroupWithManager(db, "unavailable");
        var vehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = group.Id, Fahrzeugkennung = "A", Kennzeichen = "K" };
        db.Vehicles.Add(vehicle);
        db.SaveChanges();

        var controller = CreateController(db, manager);

        var unavailableResult = await controller.SetVehicleUnavailable(vehicle.Id, new SetVehicleUnavailableRequest("Werkstatt"));
        var unavailableOk = Assert.IsType<Ok<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>(unavailableResult.Result);
        Assert.False(unavailableOk.Value!.IsAvailable);
        Assert.Equal("Werkstatt", unavailableOk.Value.UnavailableReason);
        Assert.NotNull(unavailableOk.Value.UnavailableSince);

        var availableResult = await controller.SetVehicleAvailable(vehicle.Id);
        var availableOk = Assert.IsType<Ok<Data.Mappers.VehicleMapperDTOs.VehicleDTO>>(availableResult.Result);
        Assert.True(availableOk.Value!.IsAvailable);
        Assert.Null(availableOk.Value.UnavailableReason);
        Assert.Null(availableOk.Value.UnavailableSince);
    }
}
