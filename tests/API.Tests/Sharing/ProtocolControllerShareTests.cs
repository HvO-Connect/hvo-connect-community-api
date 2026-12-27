using System.Security.Claims;
using API.Controllers;
using API.Data;
using API.Services.Sharing;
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

namespace API.Tests.Sharing;

// Checks when a share can be created: setting of the server, state of the protocol, template and rights.
public class ProtocolControllerShareTests
{
    private sealed class Harness
    {
        public ProtocolController Controller { get; init; } = null!;
        public ShareTestEnvironment Shares { get; init; } = null!;
        public IOpenSearchClient OpenSearch { get; init; } = null!;
    }

    private static ISearchResponse<T> Response<T>(params T[] docs) where T : class
    {
        // NSubstitute needs finished mocks here.
        var hits = new List<IHit<T>>();
        foreach (var d in docs)
        {
            var hit = Substitute.For<IHit<T>>();
            hit.Id.Returns(d is ProtocolOwner p ? p.Id : d is TemplateOwner t ? t.Id : "id");
            hit.Source.Returns(d);
            hits.Add(hit);
        }

        var response = Substitute.For<ISearchResponse<T>>();
        response.IsValid.Returns(true);
        response.Documents.Returns(docs.ToList());
        response.Hits.Returns(hits);
        return response;
    }

    private static Harness Build(ProtocolState state, bool templateAllowsSharing, bool userMayAccess = true,
        bool sharingEnabled = true)
    {
        var shares = new ShareTestEnvironment(o => o.Enabled = sharingEnabled);

        var group = new Group { Id = Guid.NewGuid(), Name = "G", Roles = new List<GroupRole>() };
        var role = new GroupRole
        {
            Id = Guid.NewGuid(), Name = "R", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>()
        };
        if (userMayAccess)
            role.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols));
        group.Roles.Add(role);

        var user = new UserEntity
        {
            Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u-" + Guid.NewGuid(), Name = "U",
            FirstName = "Test", LastName = "User", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(),
            GroupRoles = new List<GroupRole> { role },
        };
        role.RoleUserMembers.Add(user);
        shares.Db.Groups.Add(group);
        shares.Db.GroupRoles.Add(role);
        shares.Db.UserEntities.Add(user);
        shares.Db.SaveChanges();

        var protocol = new ProtocolOwner
        {
            Id = "proto-1",
            userID = user.Id.ToString(),
            groupID = new List<string> { group.Id.ToString() },
            ProtocolModel = new ProtocolModel { Id = "tmpl-1", version = 1, State = state, Schema = new List<FilledSchema>() },
        };
        var template = new TemplateOwner
        {
            Id = "tmpl-1", userID = user.Id.ToString(), groupID = new List<string> { group.Id.ToString() }, version = 1,
            templateModel = new TemplateModel { Name = "T", AllowSharing = templateAllowsSharing, Schema = new List<Schema>() },
        };

        var protocolResponse = Response(protocol);
        var templateResponse = Response(template);
        var openSearch = Substitute.For<IOpenSearchClient>();
        openSearch.SearchAsync<ProtocolOwner>(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(protocolResponse));
        openSearch.SearchAsync<TemplateOwner>(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(templateResponse));

        var minio = Substitute.For<IMinioClient>();
        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var controller = new ProtocolController(Substitute.For<ILogger<ProtocolController>>(), openSearch, shares.Db, minio,
            Substitute.For<IMediator>(), shareService: shares.Service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], "TestAuth")),
                },
            },
        };

        return new Harness { Controller = controller, Shares = shares, OpenSearch = openSearch };
    }

    private static int StatusOf(IActionResult? result) => result switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        ForbidResult => 403,
        _ => -1,
    };

    [Fact]
    public async Task CreateShare_WhenTheInstanceHasSharingSwitchedOff_IsNotFound()
    {
        var h = Build(ProtocolState.Approved, templateAllowsSharing: true, sharingEnabled: false);

        var result = await h.Controller.CreateShare("proto-1", new CreateShareRequest());

        Assert.Equal(404, StatusOf(result.Result));
        Assert.Empty(h.Shares.Db.ProtocolShares);
    }

    [Theory]
    [InlineData(ProtocolState.NotApproved)]
    [InlineData(ProtocolState.InApproval)]
    public async Task CreateShare_ForAProtocolThatIsNotApproved_IsAConflict(ProtocolState state)
    {
        var h = Build(state, templateAllowsSharing: true);

        var result = await h.Controller.CreateShare("proto-1", new CreateShareRequest());

        Assert.Equal(409, StatusOf(result.Result));
        Assert.Empty(h.Shares.Db.ProtocolShares);
    }

    [Fact]
    public async Task CreateShare_WhenTheTemplateDoesNotAllowSharing_IsForbidden_AndSaysWhy()
    {
        var h = Build(ProtocolState.Approved, templateAllowsSharing: false);

        var result = await h.Controller.CreateShare("proto-1", new CreateShareRequest());

        Assert.Equal(403, StatusOf(result.Result));
        Assert.Contains("template", (result.Result as ObjectResult)?.Value?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Empty(h.Shares.Db.ProtocolShares);
    }

    [Fact]
    public async Task CreateShare_ForAUserWithoutAccessToTheProtocol_IsForbidden()
    {
        var h = Build(ProtocolState.Approved, templateAllowsSharing: true, userMayAccess: false);

        var result = await h.Controller.CreateShare("proto-1", new CreateShareRequest());

        Assert.Equal(403, StatusOf(result.Result));
        Assert.Empty(h.Shares.Db.ProtocolShares);
    }

    [Fact]
    public async Task CreateShare_WithoutASignedPdf_NeverFallsBackToSomethingElse()
    {
        // There is no signed PDF, and it can't be created in this test.
        var h = Build(ProtocolState.Approved, templateAllowsSharing: true);

        var result = await h.Controller.CreateShare("proto-1", new CreateShareRequest());

        Assert.Equal(409, StatusOf(result.Result));
        Assert.Empty(h.Shares.Db.ProtocolShares);
        Assert.Empty(h.Shares.Store.Objects);
    }

    [Fact]
    public async Task ListShares_ForAUserWithoutAccess_IsForbidden_AndRevokeToo()
    {
        var h = Build(ProtocolState.Approved, templateAllowsSharing: true, userMayAccess: false);

        Assert.Equal(403, StatusOf((await h.Controller.ListShares("proto-1")).Result));
        Assert.Equal(403, StatusOf(await h.Controller.RevokeShare("proto-1", Guid.NewGuid())));
    }

    [Fact]
    public async Task ListShares_AndRevoke_WorkForAUserWithAccess()
    {
        var h = Build(ProtocolState.Approved, templateAllowsSharing: true);
        var created = await h.Shares.Service.CreateAsync("proto-1", Guid.NewGuid(), [1, 2, 3], default);
        var share = created.Share!;

        var list = await h.Controller.ListShares("proto-1");
        var body = Assert.IsAssignableFrom<IEnumerable<ShareSummaryResponse>>(Assert.IsType<OkObjectResult>(list.Result).Value);
        Assert.Equal(share.Kennung, Assert.Single(body).Kennung);

        Assert.IsType<NoContentResult>(await h.Controller.RevokeShare("proto-1", share.Id));
        Assert.Empty(await h.Shares.Service.ListActiveAsync("proto-1", default));
        Assert.IsType<NotFoundResult>(await h.Controller.RevokeShare("proto-1", share.Id));
    }

    [Fact]
    public async Task RevokeShare_CannotReachAShareOfAnotherProtocol()
    {
        var h = Build(ProtocolState.Approved, templateAllowsSharing: true);
        var other = (await h.Shares.Service.CreateAsync("someone-elses-protocol", Guid.NewGuid(), [1], default)).Share!;

        Assert.IsType<NotFoundResult>(await h.Controller.RevokeShare("proto-1", other.Id));
        Assert.Single(await h.Shares.Service.ListActiveAsync("someone-elses-protocol", default));
    }

    [Fact]
    public void SharingConfig_ReflectsTheInstanceSwitch()
    {
        var on = Build(ProtocolState.Approved, true);
        var off = Build(ProtocolState.Approved, true, sharingEnabled: false);

        var enabled = Assert.IsType<OkObjectResult>(on.Controller.GetSharingConfig(Microsoft.Extensions.Options.Options.Create(on.Shares.Options)).Result);
        var disabled = Assert.IsType<OkObjectResult>(off.Controller.GetSharingConfig(Microsoft.Extensions.Options.Options.Create(off.Shares.Options)).Result);

        Assert.True(((ShareConfigResponse)enabled.Value!).Enabled);
        Assert.Equal(2, ((ShareConfigResponse)enabled.Value!).MaxDownloads);
        Assert.False(((ShareConfigResponse)disabled.Value!).Enabled);
    }
}
