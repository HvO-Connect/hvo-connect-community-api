using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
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
using Xunit;

namespace API.Tests.VehicleTests;

// Tests the logbook through the real POST endpoint. Only OpenSearch is a mock.
public class UnitTestVehicleTripLedger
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

    private static ISearchResponse<T> CreateMockSearchResponse<T>(List<T> docs) where T : class
    {
        var searchResponse = Substitute.For<ISearchResponse<T>>();
        searchResponse.IsValid.Returns(true);
        searchResponse.Documents.Returns(docs);

        var hits = docs.Select(d =>
        {
            var hit = Substitute.For<IHit<T>>();
            hit.Id.Returns(Guid.NewGuid().ToString());
            hit.Index.Returns("protocols");
            hit.Source.Returns(d);
            return hit;
        }).ToList();

        searchResponse.Hits.Returns(hits);
        return searchResponse;
    }

    private static string VehicleTripValue(string type, string value) =>
        $"{{\"Type\":\"{type}\",\"Value\":\"{value}\"}}";

    private static List<string?> BuildVehicleTripValues(
        Guid vehicleId, string vehicleLabel, int start, int end,
        string usageStart = "2026-01-15T08:00:00", string usageEnd = "2026-01-15T09:00:00",
        string purpose = "Übungsdienst", string driverName = "Max Mustermann", Guid? driverUserId = null) =>
        new List<string?>
        {
            VehicleTripValue("VehicleId", vehicleId.ToString()),
            VehicleTripValue("VehicleLabel", vehicleLabel),
            VehicleTripValue("Start", start.ToString()),
            VehicleTripValue("End", end.ToString()),
            VehicleTripValue("UsageStart", usageStart),
            VehicleTripValue("UsageEnd", usageEnd),
            VehicleTripValue("Purpose", purpose),
            VehicleTripValue("DriverName", driverName),
        }.Concat(driverUserId.HasValue
            ? new[] { VehicleTripValue("DriverUserId", driverUserId.Value.ToString()) }
            : Array.Empty<string>())
        .ToList();

    private sealed class TestContext
    {
        public required ApplicationDbContext Db { get; init; }
        public required IOpenSearchClient OsClient { get; init; }
        public required Group Group { get; init; }
        public required UserEntity User { get; init; }
        public required TemplateOwner Template { get; init; }
        public required string FixedProtocolId { get; init; }
    }

    // Every POST returns the same id, so a second one works like a correction of the same protocol.
    private static TestContext SetUp(string suffix)
    {
        var db = CreateInMemoryDb();

        var group = new Group { Id = Guid.NewGuid(), Name = $"G-{suffix}", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Filler", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>(), RoleUserMembers = new List<UserEntity>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        group.Roles.Add(role);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = $"u-{suffix}", Name = "U", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        db.Groups.Add(group);
        db.GroupRoles.Add(role);
        db.UserEntities.Add(user);
        db.SaveChanges();

        var templateModel = new TemplateModel
        {
            Name = "Fahrtenbuch",
            ApprovalProcess = false,
            NameFieldOfProtocol = new List<string> { "trip-1" },
            Schema = new List<Schema>
            {
                new()
                {
                    Name = "S",
                    Elements = new List<Element> { new() { ID = "trip-1", Name = "Fahrtenbuch", Type = "VehicleTrip" } }
                }
            }
        };

        var template = new TemplateOwner
        {
            Id = $"tmpl-{suffix}",
            templateModel = templateModel,
            userID = user.Id.ToString(),
            groupID = new List<string> { group.Id.ToString() },
            version = 1
        };

        var osClient = Substitute.For<IOpenSearchClient>();
        var templateResp = CreateMockSearchResponse(new List<TemplateOwner> { template });
        osClient.SearchAsync<TemplateOwner>(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(templateResp));

        var fixedProtocolId = $"proto-{suffix}";
        var indexResp = Substitute.For<IndexResponse>();
        indexResp.IsValid.Returns(true);
        var idProp = indexResp.GetType().GetProperty("Id", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        idProp?.GetSetMethod(true)?.Invoke(indexResp, new object[] { fixedProtocolId });
        osClient.IndexAsync(Arg.Any<ProtocolOwner>(), Arg.Any<Func<IndexDescriptor<ProtocolOwner>, IIndexRequest<ProtocolOwner>>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(indexResp));

        return new TestContext { Db = db, OsClient = osClient, Group = group, User = user, Template = template, FixedProtocolId = fixedProtocolId };
    }

    private static ProtocolController CreateController(TestContext ctx)
    {
        var minio = Substitute.For<IMinioClient>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        return new ProtocolController(Substitute.For<ILogger<ProtocolController>>(), ctx.OsClient, ctx.Db, minio, Substitute.For<IMediator>())
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(ctx.User) }
        };
    }

    private static ProtocolModel BuildApprovedProtocolModel(TestContext ctx, List<string?> tripValues) => new()
    {
        Id = ctx.Template.Id,
        version = 1,
        groupIds = new List<string> { ctx.Group.Id.ToString() },
        markAsDraft = false,
        State = ProtocolState.NotApproved, // The server changes it to Approved
        Schema = new List<FilledSchema>
        {
            new() { Name = "S", Elements = new List<FilledElements> { new() { ID = "trip-1", Value = tripValues } } }
        }
    };

    [Fact]
    public async Task ApprovedPost_CreatesLedgerEntry_AndSetsCurrentOdometerKm()
    {
        var ctx = SetUp("create");
        var vehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = ctx.Group.Id, Fahrzeugkennung = "1/83-1", Kennzeichen = "K-1" };
        ctx.Db.Vehicles.Add(vehicle);
        ctx.Db.SaveChanges();

        var controller = CreateController(ctx);
        var model = BuildApprovedProtocolModel(ctx, BuildVehicleTripValues(vehicle.Id, "1/83-1", 100, 250));

        var action = await controller.Post(model);
        Assert.IsType<OkObjectResult>(action.Result);

        var entry = ctx.Db.VehicleTripEntries.Single();
        Assert.Equal(vehicle.Id, entry.VehicleId);
        Assert.Equal(ctx.FixedProtocolId, entry.ProtocolId);
        Assert.Equal("trip-1", entry.ElementId);
        Assert.Equal(100, entry.StartKm);
        Assert.Equal(250, entry.EndKm);
        Assert.Equal(150, entry.DrivenKm);
        Assert.Equal("Max Mustermann", entry.DriverName);

        Assert.Equal(250, ctx.Db.Vehicles.Single().CurrentOdometerKm);
    }

    [Fact]
    public async Task ApprovedPost_WithLowerEndKmThanCurrentMax_CreatesNewEntry_ButDoesNotLowerCache()
    {
        var ctx = SetUp("lower");
        var vehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = ctx.Group.Id, Fahrzeugkennung = "1/83-1", Kennzeichen = "K-1", CurrentOdometerKm = 500 };
        ctx.Db.Vehicles.Add(vehicle);
        ctx.Db.SaveChanges();

        var controller = CreateController(ctx);
        // An older trip that was approved later, with a lower value
        var model = BuildApprovedProtocolModel(ctx, BuildVehicleTripValues(vehicle.Id, "1/83-1", 200, 300));

        await controller.Post(model);

        Assert.Single(ctx.Db.VehicleTripEntries); // The trip is still stored
        Assert.Equal(500, ctx.Db.Vehicles.Single().CurrentOdometerKm); // The highest value stays
    }

    [Fact]
    public async Task ReapprovingSameProtocolElement_UpdatesExistingEntry_InsteadOfDuplicating()
    {
        var ctx = SetUp("upsert");
        var vehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = ctx.Group.Id, Fahrzeugkennung = "1/83-1", Kennzeichen = "K-1" };
        ctx.Db.Vehicles.Add(vehicle);
        ctx.Db.SaveChanges();

        var controller = CreateController(ctx);

        await controller.Post(BuildApprovedProtocolModel(ctx, BuildVehicleTripValues(vehicle.Id, "1/83-1", 100, 500)));
        Assert.Equal(500, ctx.Db.Vehicles.Single().CurrentOdometerKm);

        // A correction with a lower value must also lower the value of the vehicle.
        await controller.Post(BuildApprovedProtocolModel(ctx, BuildVehicleTripValues(vehicle.Id, "1/83-1", 100, 400)));

        var entry = Assert.Single(ctx.Db.VehicleTripEntries); // Changed, not added
        Assert.Equal(400, entry.EndKm);
        Assert.Equal(400, ctx.Db.Vehicles.Single().CurrentOdometerKm); // Calculated again
    }

    [Fact]
    public async Task Post_RejectsVehicleFromAnotherGroup()
    {
        var ctx = SetUp("wrong-group");
        var otherGroup = new Group { Id = Guid.NewGuid(), Name = "Other", Roles = new List<GroupRole>() };
        ctx.Db.Groups.Add(otherGroup);
        var vehicleInOtherGroup = new Vehicle { Id = Guid.NewGuid(), GroupId = otherGroup.Id, Fahrzeugkennung = "Other-1", Kennzeichen = "K-O" };
        ctx.Db.Vehicles.Add(vehicleInOtherGroup);
        ctx.Db.SaveChanges();

        var controller = CreateController(ctx);
        var model = BuildApprovedProtocolModel(ctx, BuildVehicleTripValues(vehicleInOtherGroup.Id, "Other-1", 100, 200));

        var action = await controller.Post(model);

        Assert.IsType<BadRequestObjectResult>(action.Result);
        Assert.Empty(ctx.Db.VehicleTripEntries);
    }

    [Fact]
    public async Task Post_RejectsArchivedVehicle()
    {
        var ctx = SetUp("archived");
        var vehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = ctx.Group.Id, Fahrzeugkennung = "1/83-1", Kennzeichen = "K-1", IsArchived = true };
        ctx.Db.Vehicles.Add(vehicle);
        ctx.Db.SaveChanges();

        var controller = CreateController(ctx);
        var model = BuildApprovedProtocolModel(ctx, BuildVehicleTripValues(vehicle.Id, "1/83-1", 100, 200));

        var action = await controller.Post(model);

        Assert.IsType<BadRequestObjectResult>(action.Result);
        Assert.Empty(ctx.Db.VehicleTripEntries);
    }

    [Fact]
    public async Task Post_AcceptsSharedVehicleFromAncestorGroup()
    {
        // The vehicle belongs to the parent group and is shared, so it is allowed.
        var ctx = SetUp("shared-ancestor");
        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var link = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = ctx.Group.Id, Child = ctx.Group };
        parent.Children.Add(link);
        ctx.Group.Parents.Add(link);
        ctx.Db.Groups.Add(parent);
        ctx.Db.GroupParentChildLinks.Add(link);

        var sharedVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = parent.Id, Fahrzeugkennung = "Shared-1", Kennzeichen = "K-S", IsSharedWithSubgroups = true };
        ctx.Db.Vehicles.Add(sharedVehicle);
        ctx.Db.SaveChanges();

        var controller = CreateController(ctx);
        var model = BuildApprovedProtocolModel(ctx, BuildVehicleTripValues(sharedVehicle.Id, "Shared-1", 100, 200));

        var action = await controller.Post(model);

        Assert.IsType<OkObjectResult>(action.Result);
        Assert.Single(ctx.Db.VehicleTripEntries);
    }

    [Fact]
    public async Task Post_RejectsNonSharedVehicleFromAncestorGroup()
    {
        // The vehicle belongs to the parent group, but is not shared.
        var ctx = SetUp("unshared-ancestor");
        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var link = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = ctx.Group.Id, Child = ctx.Group };
        parent.Children.Add(link);
        ctx.Group.Parents.Add(link);
        ctx.Db.Groups.Add(parent);
        ctx.Db.GroupParentChildLinks.Add(link);

        var notSharedVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = parent.Id, Fahrzeugkennung = "NotShared-1", Kennzeichen = "K-N", IsSharedWithSubgroups = false };
        ctx.Db.Vehicles.Add(notSharedVehicle);
        ctx.Db.SaveChanges();

        var controller = CreateController(ctx);
        var model = BuildApprovedProtocolModel(ctx, BuildVehicleTripValues(notSharedVehicle.Id, "NotShared-1", 100, 200));

        var action = await controller.Post(model);

        Assert.IsType<BadRequestObjectResult>(action.Result);
        Assert.Empty(ctx.Db.VehicleTripEntries);
    }

    [Fact]
    public async Task Post_AcceptsSharedVehicleFromGrandparentGroup()
    {
        // The vehicle is shared by a group two levels above.
        var ctx = SetUp("shared-grandparent");
        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var grandparent = new Group { Id = Guid.NewGuid(), Name = "Grandparent", Roles = new List<GroupRole>() };

        var linkGpToP = new GroupParentChildLink { ParentId = grandparent.Id, Parent = grandparent, ChildId = parent.Id, Child = parent };
        var linkPToC = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = ctx.Group.Id, Child = ctx.Group };
        grandparent.Children.Add(linkGpToP);
        parent.Parents.Add(linkGpToP);
        parent.Children.Add(linkPToC);
        ctx.Group.Parents.Add(linkPToC);

        ctx.Db.Groups.AddRange(parent, grandparent);
        ctx.Db.GroupParentChildLinks.AddRange(linkGpToP, linkPToC);

        var sharedVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = grandparent.Id, Fahrzeugkennung = "Shared-GP", Kennzeichen = "K-GP", IsSharedWithSubgroups = true };
        ctx.Db.Vehicles.Add(sharedVehicle);
        ctx.Db.SaveChanges();

        var controller = CreateController(ctx);
        var model = BuildApprovedProtocolModel(ctx, BuildVehicleTripValues(sharedVehicle.Id, "Shared-GP", 100, 200));

        var action = await controller.Post(model);

        Assert.IsType<OkObjectResult>(action.Result);
        Assert.Single(ctx.Db.VehicleTripEntries);
    }

    [Fact]
    public async Task Post_RejectsSharedVehicleFromUnrelatedSiblingGroup()
    {
        // The vehicle is shared, but by a group that is not a parent group.
        var ctx = SetUp("shared-sibling");
        var siblingGroup = new Group { Id = Guid.NewGuid(), Name = "Sibling", Roles = new List<GroupRole>() };
        ctx.Db.Groups.Add(siblingGroup);

        var sharedVehicle = new Vehicle { Id = Guid.NewGuid(), GroupId = siblingGroup.Id, Fahrzeugkennung = "Shared-Sib", Kennzeichen = "K-Sib", IsSharedWithSubgroups = true };
        ctx.Db.Vehicles.Add(sharedVehicle);
        ctx.Db.SaveChanges();

        var controller = CreateController(ctx);
        var model = BuildApprovedProtocolModel(ctx, BuildVehicleTripValues(sharedVehicle.Id, "Shared-Sib", 100, 200));

        var action = await controller.Post(model);

        Assert.IsType<BadRequestObjectResult>(action.Result);
        Assert.Empty(ctx.Db.VehicleTripEntries);
    }
}
