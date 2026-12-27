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
using NSubstitute;
using OpenSearch.Client;

namespace API.Tests.Protocol;

public class UnitTestProtocolHistory
{
    private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IOpenSearchClient _osClient = Substitute.For<IOpenSearchClient>();
    private readonly Group _group = new() { Id = Guid.NewGuid(), Name = "Group", Roles = new List<GroupRole>() };
    private readonly UserEntity _user;
    private readonly ProtocolController _controller;

    public UnitTestProtocolHistory()
    {
        var role = new GroupRole { Id = Guid.NewGuid(), Name = "Role", Group = _group, GroupId = _group.Id, Permissions = new List<GroupPermission>() };
        role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteProtocols));
        _group.Roles.Add(role);
        _user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "user", Name = "User", FirstName = "Test", LastName = "User", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
        role.RoleUserMembers.Add(_user);
        _db.Groups.Add(_group);
        _db.GroupRoles.Add(role);
        _db.UserEntities.Add(_user);
        _db.SaveChanges();

        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, _user.Id.ToString())], "TestAuth"))
        };
        _controller = new ProtocolController(Substitute.For<ILogger<ProtocolController>>(), _osClient, _db,
            Substitute.For<IMinioClient>(), Substitute.For<IMediator>())
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };
        SetTemplate();
    }

    [Fact]
    public async Task NewProtocolIgnoresTheHistoryOfTheClient()
    {
        ProtocolOwner? saved = null;
        var response = Substitute.For<IndexResponse>();
        response.IsValid.Returns(true);
        _osClient.IndexAsync(Arg.Do<ProtocolOwner>(owner => saved = owner),
                Arg.Any<Func<IndexDescriptor<ProtocolOwner>, IIndexRequest<ProtocolOwner>>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(response));

        await _controller.Post(CreateProtocol("120", Entry("fake", "Somebody Else")));

        Assert.NotNull(saved);
        Assert.Empty(HistoryOf(saved));
    }

    [Fact]
    public async Task ChangedValueIsRecordedByTheServer()
    {
        var saved = await Change(CreateProtocol("120"), CreateProtocol("140"));

        var entry = Assert.Single(HistoryOf(saved));
        Assert.Equal("120", Assert.Single(entry.Value));
        Assert.Equal("Test User", entry.ModifiedBy);
    }

    [Fact]
    public async Task StoredHistoryIsKept()
    {
        var saved = await Change(CreateProtocol("120", Entry("100", "First User")), CreateProtocol("140"));

        Assert.Equal(["100", "120"], HistoryOf(saved).Select(entry => entry.Value.Single()));
        Assert.Equal(["First User", "Test User"], HistoryOf(saved).Select(entry => entry.ModifiedBy));
    }

    [Fact]
    public async Task InventedEntriesAreIgnored()
    {
        var saved = await Change(CreateProtocol("120"), CreateProtocol("120", Entry("fake", "Somebody Else")));

        Assert.Empty(HistoryOf(saved));
    }

    [Fact]
    public async Task StoredEntriesCanNotBeReplaced()
    {
        var stored = Entry("100", "First User");
        var fake = Entry("fake", stored.ModifiedBy);

        var saved = await Change(CreateProtocol("120", stored), CreateProtocol("120", fake));

        Assert.Equal("100", Assert.Single(HistoryOf(saved)).Value.Single());
    }

    private async Task<ProtocolOwner> Change(ProtocolModel stored, ProtocolModel changed)
    {
        ProtocolOwner? saved = null;
        var existing = new ProtocolOwner
        {
            Id = "protocol",
            userID = _user.Id.ToString(),
            groupID = [_group.Id.ToString()],
            ProtocolModel = stored
        };
        var found = SearchResult(existing);
        _osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(found));
        var response = Substitute.For<UpdateResponse<ProtocolOwner>>();
        response.IsValid.Returns(true);
        _osClient.UpdateAsync<ProtocolOwner>(Arg.Any<DocumentPath<ProtocolOwner>>(),
                Arg.Do<Func<UpdateDescriptor<ProtocolOwner, ProtocolOwner>, IUpdateRequest<ProtocolOwner, ProtocolOwner>>>(
                    update => saved = update(new UpdateDescriptor<ProtocolOwner, ProtocolOwner>("protocols", "protocol")).Doc),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(response));

        Assert.IsType<OkResult>(await _controller.Put(existing.Id, changed));
        return saved!;
    }

    private static List<FilledElementHistory> HistoryOf(ProtocolOwner owner) =>
        owner.ProtocolModel.Schema.Single().Elements.Single().History ?? [];

    private static FilledElementHistory Entry(string value, string modifiedBy) => new()
    {
        Value = [value],
        ModifiedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        ModifiedBy = modifiedBy
    };

    private ProtocolModel CreateProtocol(string value, params FilledElementHistory[] history) => new()
    {
        Id = "template",
        version = 1,
        groupIds = [_group.Id.ToString()],
        markAsDraft = false,
        State = ProtocolState.NotApproved,
        date = DateTime.UtcNow,
        Schema = [new FilledSchema { Name = "S", Elements = [new FilledElements { ID = "e1", Value = [value], History = [.. history] }] }]
    };

    private void SetTemplate()
    {
        var template = SearchResult(new TemplateOwner
        {
            Id = "template",
            version = 1,
            groupID = [_group.Id.ToString()],
            templateModel = new TemplateModel
            {
                Name = "Template",
                ApprovalProcess = true,
                NameFieldOfProtocol = [],
                Schema = [new Schema { Name = "S", Elements = [new Element { ID = "e1", Name = "E1", Type = "Text" }] }]
            }
        });
        _osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(template));
    }

    private static ISearchResponse<T> SearchResult<T>(T document) where T : class
    {
        var hit = Substitute.For<IHit<T>>();
        hit.Id.Returns("protocol");
        hit.Index.Returns("protocols");
        hit.Source.Returns(document);
        var response = Substitute.For<ISearchResponse<T>>();
        response.IsValid.Returns(true);
        response.Documents.Returns([document]);
        response.Hits.Returns([hit]);
        return response;
    }
}
