using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using API.Controllers.CsvExport.Resolver;
using API.Data;
using HVO.Domain.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace API.Tests.VehicleTests;

public class UnitTestVehicleTripResolver
{
    private static ApplicationDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options);
    }

    private static (Group group, UserEntity user) SeedGroupWithReadStatistics(ApplicationDbContext db, string suffix)
    {
        var group = new Group { Id = Guid.NewGuid(), Name = $"G-{suffix}", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Reader", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadStatistics));
        group.Roles.Add(role);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = $"reader-{suffix}", Name = "Reader", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        db.Groups.Add(group);
        db.GroupRoles.Add(role);
        db.UserEntities.Add(user);
        db.SaveChanges();

        return (group, user);
    }

    [Fact]
    public async Task ResolveAsync_ReturnsOneBucketPerVehicle_WithTripsSummedCorrectly()
    {
        using var db = CreateInMemoryDb();
        var (group, user) = SeedGroupWithReadStatistics(db, "resolve");

        var vehicleA = new Vehicle { Id = Guid.NewGuid(), GroupId = group.Id, Fahrzeugkennung = "A", Kennzeichen = "K-A", CurrentOdometerKm = 500 };
        var vehicleB = new Vehicle { Id = Guid.NewGuid(), GroupId = group.Id, Fahrzeugkennung = "B", Kennzeichen = "K-B" };
        db.Vehicles.AddRange(vehicleA, vehicleB);

        var inRange1 = new VehicleTripEntry { Id = Guid.NewGuid(), VehicleId = vehicleA.Id, GroupId = group.Id, ProtocolId = "p1", TemplateId = "t", ElementId = "e1", DriverName = "D1", UsageStart = new DateTime(2026, 1, 10), UsageEnd = new DateTime(2026, 1, 10, 1, 0, 0), Purpose = "P", StartKm = 100, EndKm = 300, DrivenKm = 200 };
        var inRange2 = new VehicleTripEntry { Id = Guid.NewGuid(), VehicleId = vehicleA.Id, GroupId = group.Id, ProtocolId = "p2", TemplateId = "t", ElementId = "e1", DriverName = "D2", UsageStart = new DateTime(2026, 1, 20), UsageEnd = new DateTime(2026, 1, 20, 1, 0, 0), Purpose = "P", StartKm = 300, EndKm = 500, DrivenKm = 200 };
        var outOfRange = new VehicleTripEntry { Id = Guid.NewGuid(), VehicleId = vehicleA.Id, GroupId = group.Id, ProtocolId = "p3", TemplateId = "t", ElementId = "e1", DriverName = "D3", UsageStart = new DateTime(2026, 2, 5), UsageEnd = new DateTime(2026, 2, 5, 1, 0, 0), Purpose = "P", StartKm = 500, EndKm = 600, DrivenKm = 100 };
        db.VehicleTripEntries.AddRange(inRange1, inRange2, outOfRange);
        db.SaveChanges();

        var resolver = new VehicleTripResolver(db);
        var buckets = await resolver.ResolveAsync(user, group.Id, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 1, 31, 0, 0, 0, TimeSpan.Zero), onlyOwnGroup: true, default);

        Assert.Equal(2, buckets.Count); // One for each vehicle

        var bucketA = buckets.Single(b => b.VehicleId == vehicleA.Id);
        Assert.Equal(2, bucketA.Trips.Count); // Without the trip in February
        Assert.Equal(400, bucketA.Trips.Sum(t => t.DrivenKm));
        Assert.Equal(500, bucketA.CurrentOdometerKm);

        var bucketB = buckets.Single(b => b.VehicleId == vehicleB.Id);
        Assert.Empty(bucketB.Trips); // Also for vehicles without a trip
    }

    [Fact]
    public async Task ResolveAsync_Throws_WhenUserLacksReadStatistics()
    {
        using var db = CreateInMemoryDb();
        var group = new Group { Id = Guid.NewGuid(), Name = "G-no-rights", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "NoRights", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        group.Roles.Add(role);
        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "no-rights", Name = "U", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);
        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

        var resolver = new VehicleTripResolver(db);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            resolver.ResolveAsync(user, group.Id, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow, onlyOwnGroup: true, default));
    }

    [Fact]
    public async Task ResolveAsync_ExcludesArchivedVehicles()
    {
        using var db = CreateInMemoryDb();
        var (group, user) = SeedGroupWithReadStatistics(db, "archived");

        var active = new Vehicle { Id = Guid.NewGuid(), GroupId = group.Id, Fahrzeugkennung = "Active", Kennzeichen = "K" };
        var archived = new Vehicle { Id = Guid.NewGuid(), GroupId = group.Id, Fahrzeugkennung = "Archived", Kennzeichen = "K", IsArchived = true };
        db.Vehicles.AddRange(active, archived);
        db.SaveChanges();

        var resolver = new VehicleTripResolver(db);
        var buckets = await resolver.ResolveAsync(user, group.Id, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow, onlyOwnGroup: true, default);

        Assert.Single(buckets, b => b.VehicleId == active.Id);
    }

    [Fact]
    public async Task ResolveAsync_IncludesDescendantGroupVehicles_WhenOnlyOwnGroupFalse_ButNotWhenTrue()
    {
        using var db = CreateInMemoryDb();
        var (user, parent, childVehicle) = SeedParentWithChildVehicle(db, PermissionIdentifiers.ReadChildGroupStatistics);

        var resolver = new VehicleTripResolver(db);

        var withCascade = await resolver.ResolveAsync(user, parent.Id, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow, onlyOwnGroup: false, default);
        Assert.Single(withCascade, b => b.VehicleId == childVehicle.Id);

        var ownOnly = await resolver.ResolveAsync(user, parent.Id, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow, onlyOwnGroup: true, default);
        Assert.DoesNotContain(ownOnly, b => b.VehicleId == childVehicle.Id);
    }

    // Statistics of subgroups only need ReadChildGroupStatistics.
    [Fact]
    public async Task ResolveAsync_ExcludesDescendantGroupVehicles_WhenParentHasOnlyEditHierarchy()
    {
        using var db = CreateInMemoryDb();
        var (user, parent, childVehicle) = SeedParentWithChildVehicle(db, PermissionIdentifiers.EditHierarchy);

        var resolver = new VehicleTripResolver(db);

        var buckets = await resolver.ResolveAsync(user, parent.Id, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow, onlyOwnGroup: false, default);
        Assert.DoesNotContain(buckets, b => b.VehicleId == childVehicle.Id);
    }

    private static (UserEntity User, Group Parent, Vehicle ChildVehicle) SeedParentWithChildVehicle(ApplicationDbContext db, string childPermission)
    {
        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };

        var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentReader", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadStatistics));
        parentRole.Permissions.Add(new GroupPermission(childPermission));
        parent.Roles.Add(parentRole);

        var link = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child };
        parent.Children.Add(link);
        child.Parents.Add(link);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "parent-reader", Name = "PR", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRole } };
        parentRole.RoleUserMembers.Add(user);

        var childVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = child.Id, Fahrzeugkennung = "Child-1", Kennzeichen = "K-1" };

        db.Groups.AddRange(parent, child);
        db.GroupRoles.Add(parentRole);
        db.UserEntities.Add(user);
        db.GroupParentChildLinks.Add(link);
        db.Vehicles.Add(childVehicle);
        db.SaveChanges();

        return (user, parent, childVehicle);
    }
}
