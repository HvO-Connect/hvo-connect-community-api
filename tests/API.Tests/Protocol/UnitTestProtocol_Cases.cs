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

namespace API.Tests.Protocol;

public class UnitTestProtocol_Cases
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
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())
        }, "TestAuth");
        http.User = new ClaimsPrincipal(identity);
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
            var idProp = d?.GetType().GetProperty("Id");
            if (idProp != null)
            {
                var idVal = idProp.GetValue(d) as string ?? Guid.NewGuid().ToString();
                hit.Id.Returns(idVal);
            }
            hit.Index.Returns("protocols");
            hit.Source.Returns(d);
            return hit;
        }).ToList();

        searchResponse.Hits.Returns(hits);
        return searchResponse;
    }

    [Fact]
    public async Task Post_ReturnsOk_WhenUserHasWriteProtocols()
    {
        using var db = CreateInMemoryDb();

        var group = new Group { Id = Guid.NewGuid(), Name = "G-PostOK", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Role", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        group.Roles.Add(role);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u-post-ok", Name = "U", FirstName = "U", LastName = "Ok", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var templateModel = new TemplateModel
        {
            Name = "T",
            ApprovalProcess = false,
            NameFieldOfProtocol = new List<string> { "e1" },
            Schema = new List<Schema>
            {
                new Schema
                {
                    Name = "S",
                    Elements = new List<Element> { new Element { ID = "e1", Name = "E1", Type = "Text" } }
                }
            }
        };

        var template = new TemplateOwner { Id = "tmpl-1", templateModel = templateModel, userID = user.Id.ToString(), groupID = new List<string> { group.Id.ToString() }, version = 1 };
        var templateResp = CreateMockSearchResponse(new List<TemplateOwner> { template });
        osClient.SearchAsync<TemplateOwner>(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(templateResp));

        var indexResp = Substitute.For<IndexResponse>();
        indexResp.IsValid.Returns(true);
        // The id can only be set with reflection.
        var idProp = indexResp.GetType().GetProperty("Id", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        var setMethod = idProp?.GetSetMethod(true);
        if (setMethod != null)
        {
            setMethod.Invoke(indexResp, new object[] { "new-id" });
        }

        osClient.IndexAsync(Arg.Any<ProtocolOwner>(), Arg.Any<Func<IndexDescriptor<ProtocolOwner>, IIndexRequest<ProtocolOwner>>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(indexResp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

        var model = new ProtocolModel { Id = template.Id, version = 1, groupIds = new List<string> { group.Id.ToString() }, markAsDraft = false, State = ProtocolState.NotApproved };
        model.Schema = new List<FilledSchema> { new FilledSchema { Name = "S", Elements = new List<FilledElements> { new FilledElements { ID = "e1", Value = new List<string?> { "v" } } } } };

        var action = await controller.Post(model);
        var ok = Assert.IsType<OkObjectResult>(action.Result);
        Assert.Equal("new-id", ok.Value);
    }

    [Fact]
    public async Task Post_ReturnsForbid_WhenUserLacksWriteProtocols()
    {
        using var db = CreateInMemoryDb();

        var group = new Group { Id = Guid.NewGuid(), Name = "G-PostNo", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Role", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
        // Without WriteProtocols
        group.Roles.Add(role);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u-post-no", Name = "U", FirstName = "U", LastName = "No", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var templateModel = new TemplateModel { Name = "T", ApprovalProcess = true, NameFieldOfProtocol = new List<string> { "e1" }, Schema = new List<Schema> { new Schema { Name = "S", Elements = new List<Element> { new Element { ID = "e1", Name = "E1", Type = "Text" } } } } };
        var template = new TemplateOwner { Id = "tmpl-2", templateModel = templateModel, userID = user.Id.ToString(), groupID = new List<string> { group.Id.ToString() }, version = 1 };
        var templateResp = CreateMockSearchResponse(new List<TemplateOwner> { template });
        osClient.SearchAsync<TemplateOwner>(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(templateResp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

        var model = new ProtocolModel { Id = template.Id, version = 1, groupIds = new List<string> { group.Id.ToString() }, markAsDraft = false, State = ProtocolState.NotApproved };
        model.Schema = new List<FilledSchema> { new FilledSchema { Name = "S", Elements = new List<FilledElements> { new FilledElements { ID = "e1", Value = new List<string?> { "v" } } } } };

        var action = await controller.Post(model);
        Assert.IsType<ForbidResult>(action.Result);
    }

    // Owner with WriteProtocols
    [Fact]
    public async Task Put_ReturnsOk_WhenOwnerHasWriteProtocols()
    {
        using var db = CreateInMemoryDb();

        var group = new Group { Id = Guid.NewGuid(), Name = "G-PutOwner", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Role", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        group.Roles.Add(role);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u-put-owner", Name = "U", FirstName = "U", LastName = "Put", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var existing = new ProtocolOwner {
            Id = "put-owner-1",
            userID = user.Id.ToString(),
            groupID = new List<string> { group.Id.ToString() },
            ProtocolModel = new ProtocolModel {
                Id = "tmpl-p",
                version = 1,
                State = ProtocolState.InApproval,
                date = DateTime.UtcNow,
                markAsDraft = false,
                Schema = new List<FilledSchema> { new FilledSchema { Name = "S", Elements = new List<FilledElements> { new FilledElements { ID = "e1", Value = new List<string?> { "v" } } } } }
            }
        };
        var searchResp = CreateMockSearchResponse(new List<ProtocolOwner> { existing });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResp));

        var updateResp = Substitute.For<UpdateResponse<ProtocolOwner>>(); updateResp.IsValid.Returns(true);
        osClient.UpdateAsync<ProtocolOwner>(Arg.Any<DocumentPath<ProtocolOwner>>(), Arg.Any<Func<UpdateDescriptor<ProtocolOwner, ProtocolOwner>, IUpdateRequest<ProtocolOwner, ProtocolOwner>>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(updateResp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };

        var foundUserResult = await controller.HttpContext.GetLoggedInUserAsync(db);
        var foundUser = foundUserResult.Value;
        var auth = GroupAccessHelper.GetAuthorizedGroupIds(foundUser, standardPermissions: new[] { PermissionIdentifiers.WriteProtocols });
        Assert.Contains(group.Id, auth);

        var protocolGroupIds = existing.groupID.Select(Guid.Parse).ToHashSet();
        Assert.True(protocolGroupIds.All(auth.Contains), "Protocol groups are not all contained in authorized groups (diagnostic)");

        var putModel = new ProtocolModel { Id = existing.ProtocolModel.Id, version = existing.ProtocolModel.version, groupIds = existing.groupID, markAsDraft = false };
        putModel.Schema = new List<FilledSchema> { new FilledSchema { Name = "S", Elements = new List<FilledElements> { new FilledElements { ID = "e1", Value = new List<string?> { "v" } } } } };
        var templateModel = new TemplateModel
        {
            Name = "T",
            ApprovalProcess = false,
            NameFieldOfProtocol = new List<string> { },
            Schema = new List<Schema> { new Schema { Name = "S", Elements = new List<Element> { new Element { ID = "e1", Name = "E1", Type = "Text" } } } }
        };
        var template = new TemplateOwner { Id = existing.ProtocolModel.Id, templateModel = templateModel, version = existing.ProtocolModel.version, groupID = existing.groupID };
        var templateResp = CreateMockSearchResponse(new List<TemplateOwner> { template });
        osClient.SearchAsync<TemplateOwner>(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(templateResp));

        var action = await controller.Put(existing.Id, putModel);
        Assert.IsType<OkResult>(action);
    }

    // Other user with both rights
    [Fact]
    public async Task Put_ReturnsOk_WhenNonOwnerHasWriteAndWriteGroupProtocols()
    {
        using var db = CreateInMemoryDb();

        var group = new Group { Id = Guid.NewGuid(), Name = "G-PutNonOwner", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Role", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteGroupProtocols));
        group.Roles.Add(role);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u-put-nonok", Name = "U", FirstName = "U", LastName = "Put", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var existing = new ProtocolOwner { Id = "put-non-1", userID = Guid.NewGuid().ToString(), groupID = new List<string> { group.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-pn", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema> { new FilledSchema { Name = "S", Elements = new List<FilledElements> { new FilledElements { ID = "e1", Value = new List<string?> { "v" } } } } } } };
        var searchResp = CreateMockSearchResponse(new List<ProtocolOwner> { existing });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResp));

        var updateResp = Substitute.For<UpdateResponse<ProtocolOwner>>(); updateResp.IsValid.Returns(true);
        osClient.UpdateAsync<ProtocolOwner>(Arg.Any<DocumentPath<ProtocolOwner>>(), Arg.Any<Func<UpdateDescriptor<ProtocolOwner, ProtocolOwner>, IUpdateRequest<ProtocolOwner, ProtocolOwner>>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(updateResp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };

        var putModel = new ProtocolModel { Id = existing.ProtocolModel.Id, version = existing.ProtocolModel.version, groupIds = existing.groupID, markAsDraft = false };
        putModel.Schema = new List<FilledSchema> { new FilledSchema { Name = "S", Elements = new List<FilledElements> { new FilledElements { ID = "e1", Value = new List<string?> { "v" } } } } };
        var templateModel = new TemplateModel
        {
            Name = "T",
            ApprovalProcess = false,
            NameFieldOfProtocol = new List<string> { },
            Schema = new List<Schema> { new Schema { Name = "S", Elements = new List<Element> { new Element { ID = "e1", Name = "E1", Type = "Text" } } } }
        };
        var template = new TemplateOwner { Id = existing.ProtocolModel.Id, templateModel = templateModel, version = existing.ProtocolModel.version, groupID = existing.groupID };
        var templateResp = CreateMockSearchResponse(new List<TemplateOwner> { template });
        osClient.SearchAsync<TemplateOwner>(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(templateResp));

        var action = await controller.Put(existing.Id, putModel);
        Assert.IsType<OkResult>(action);
    }

    // Other user with only WriteProtocols
    [Fact]
    public async Task Put_ReturnsForbid_WhenNonOwnerHasOnlyWriteProtocols()
    {
        using var db = CreateInMemoryDb();

        var group = new Group { Id = Guid.NewGuid(), Name = "G-PutFail", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Role", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        group.Roles.Add(role);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u-put-fail", Name = "U", FirstName = "U", LastName = "Put", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var existing = new ProtocolOwner { Id = "put-fail-1", userID = Guid.NewGuid().ToString(), groupID = new List<string> { group.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-pf", version = 1, State = ProtocolState.InApproval, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var searchResp = CreateMockSearchResponse(new List<ProtocolOwner> { existing });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };

        var putModel = new ProtocolModel { Id = existing.ProtocolModel.Id, version = existing.ProtocolModel.version, groupIds = existing.groupID, markAsDraft = false };
        var action = await controller.Put(existing.Id, putModel);
        Assert.IsType<ForbidResult>(action);
    }

    // Owner
    [Fact]
    public async Task Delete_ReturnsOk_WhenOwner()
    {
        using var db = CreateInMemoryDb();
        var group = new Group { Id = Guid.NewGuid(), Name = "G-DelOwner", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Role", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        group.Roles.Add(role);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u-del-owner", Name = "U", FirstName = "U", LastName = "Del", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var existing = new ProtocolOwner { Id = "del-owner-1", userID = user.Id.ToString(), groupID = new List<string> { group.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-d", version = 1, State = ProtocolState.Approved, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var searchResp = CreateMockSearchResponse(new List<ProtocolOwner> { existing });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResp));

        var delResp = Substitute.For<DeleteResponse>(); delResp.IsValid.Returns(true);
        osClient.DeleteAsync(Arg.Any<DeleteRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(delResp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.Delete(existing.Id);
        Assert.IsType<OkResult>(action);
    }

    // Other user with the rights of the group
    [Fact]
    public async Task Delete_ReturnsOk_WhenNonOwnerHasGroupPermissions()
    {
        using var db = CreateInMemoryDb();
        var group = new Group { Id = Guid.NewGuid(), Name = "G-DelNonOwner", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Role", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteGroupProtocols));
        group.Roles.Add(role);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u-del-non", Name = "U", FirstName = "U", LastName = "Non", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var existing = new ProtocolOwner { Id = "del-non-1", userID = Guid.NewGuid().ToString(), groupID = new List<string> { group.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-dn", version = 1, State = ProtocolState.Approved, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var searchResp = CreateMockSearchResponse(new List<ProtocolOwner> { existing });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResp));

        var delResp = Substitute.For<DeleteResponse>(); delResp.IsValid.Returns(true);
        osClient.DeleteAsync(Arg.Any<DeleteRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(delResp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.Delete(existing.Id);
        Assert.IsType<OkResult>(action);
    }

    // Other user without the rights of the group
    [Fact]
    public async Task Delete_ReturnsForbid_WhenNonOwnerWithoutGroupPermission()
    {
        using var db = CreateInMemoryDb();
        var group = new Group { Id = Guid.NewGuid(), Name = "G-DelNonOwnerNoGroupPerm", Roles = new List<GroupRole>() };
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Role", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
        // Without WriteGroupProtocols
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        group.Roles.Add(role);

        var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u-del-non-noperm", Name = "U", FirstName = "U", LastName = "Non", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(user);

        db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var existing = new ProtocolOwner { Id = "del-non-no-1", userID = Guid.NewGuid().ToString(), groupID = new List<string> { group.Id.ToString() }, ProtocolModel = new ProtocolModel { Id = "tmpl-dnn", version = 1, State = ProtocolState.Approved, date = DateTime.UtcNow, markAsDraft = false, Schema = new List<FilledSchema>() } };
        var searchResp = CreateMockSearchResponse(new List<ProtocolOwner> { existing });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResp));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator) { ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) } };
        var action = await controller.Delete(existing.Id);
        Assert.IsType<ForbidResult>(action);
    }
}
