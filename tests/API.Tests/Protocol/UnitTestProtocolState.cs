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

public class UnitTestProtocolState
{
    private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IOpenSearchClient _osClient = Substitute.For<IOpenSearchClient>();
    private readonly Group _group = new() { Id = Guid.NewGuid(), Name = "Group", Roles = new List<GroupRole>() };
    private readonly UserEntity _user;
    private readonly ProtocolController _controller;
    private ProtocolOwner? _saved;

    public UnitTestProtocolState()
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
    }

    [Fact]
    public async Task NewProtocolCannotBeApproved()
    {
        var result = await _controller.Post(CreateProtocol(true, ProtocolState.Approved));

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Theory]
    [InlineData(true, true, ProtocolState.NotApproved)]
    [InlineData(true, false, ProtocolState.NotApproved)]
    [InlineData(null, true, ProtocolState.NotApproved)]
    [InlineData(null, false, ProtocolState.NotApproved)]
    [InlineData(false, true, ProtocolState.InApproval)]
    [InlineData(false, false, ProtocolState.Approved)]
    public async Task ChangedProtocolIgnoresTheStateOfTheClient(bool? markAsDraft, bool needsApproval, ProtocolState expected)
    {
        SetTemplate(needsApproval);
        var existing = new ProtocolOwner
        {
            Id = "protocol",
            userID = _user.Id.ToString(),
            groupID = [_group.Id.ToString()],
            ProtocolModel = CreateProtocol(false, ProtocolState.InApproval)
        };
        var found = SearchResult(existing);
        _osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(found));
        var response = Substitute.For<UpdateResponse<ProtocolOwner>>();
        response.IsValid.Returns(true);
        _osClient.UpdateAsync<ProtocolOwner>(Arg.Any<DocumentPath<ProtocolOwner>>(),
                Arg.Do<Func<UpdateDescriptor<ProtocolOwner, ProtocolOwner>, IUpdateRequest<ProtocolOwner, ProtocolOwner>>>(
                    update => _saved = update(new UpdateDescriptor<ProtocolOwner, ProtocolOwner>("protocols", "protocol")).Doc),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(response));

        var result = await _controller.Put(existing.Id, CreateProtocol(markAsDraft, ProtocolState.Approved));

        Assert.IsType<OkResult>(result);
        Assert.Equal(expected, _saved!.ProtocolModel.State);
    }

    private ProtocolModel CreateProtocol(bool? markAsDraft, ProtocolState state) => new()
    {
        Id = "template",
        version = 1,
        groupIds = [_group.Id.ToString()],
        markAsDraft = markAsDraft,
        State = state,
        date = DateTime.UtcNow,
        Schema = [new FilledSchema { Name = "S", Elements = [new FilledElements { ID = "e1", Value = ["v"] }] }]
    };

    private void SetTemplate(bool needsApproval)
    {
        var template = SearchResult(new TemplateOwner
        {
            Id = "template",
            version = 1,
            groupID = [_group.Id.ToString()],
            templateModel = new TemplateModel
            {
                Name = "Template",
                ApprovalProcess = needsApproval,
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
