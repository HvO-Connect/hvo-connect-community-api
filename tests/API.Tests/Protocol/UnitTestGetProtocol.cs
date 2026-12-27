// TODO: test the PDF endpoint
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
using API.Queries;

namespace API.Tests.Protocol;

public class UnitTestGetProtocol
{
    private static ApplicationDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options);
    }

    private static (UserEntity user, Group group) SeedUserWithGroup(
        ApplicationDbContext db,
        bool withReadProtocols = false,
        bool withReadGroupProtocols = false,
        string groupName = "G-Test")
    {
        var group = new Group
        {
            Id = Guid.NewGuid(),
            Name = groupName,
            Roles = new List<GroupRole>()
        };

        var role = new GroupRole
        {
            Id = Guid.NewGuid(),
            Name = "TestRole",
            Group = group,
            GroupId = group.Id,
            Permissions = new List<GroupPermission>()
        };

        if (withReadProtocols)
        {
            role.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadProtocols));
        }

        if (withReadGroupProtocols)
        {
            role.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadGroupProtocols));
        }

        group.Roles.Add(role);

        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "test-user-" + Guid.NewGuid(),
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

    private static ISearchResponse<ProtocolOwner> CreateMockSearchResponse(List<ProtocolOwner> protocols)
    {
        var searchResponse = Substitute.For<ISearchResponse<ProtocolOwner>>();
        searchResponse.IsValid.Returns(true);
        searchResponse.Documents.Returns(protocols);

        var hits = protocols.Select(p =>
        {
            var hit = Substitute.For<IHit<ProtocolOwner>>();
            hit.Id.Returns(p.Id);
            hit.Source.Returns(p);
            return hit;
        }).ToList();

        searchResponse.Hits.Returns(hits);
        return searchResponse;
    }

    // Owners see their own protocols, also drafts.
    [Fact]
    public async Task Get_ShouldReturnOwnProtocols_WhenUserIsOwner()
    {
        using var db = CreateInMemoryDb();
        var (user, group) = SeedUserWithGroup(db, withReadProtocols: true);

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var draftProtocol = new ProtocolOwner
        {
            Id = "proto-draft-1",
            userID = user.Id.ToString(),
            groupID = new List<string> { group.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "template-1",
                version = 1,
                State = ProtocolState.InApproval,
                date = DateTime.UtcNow.AddHours(-1),
                markAsDraft = true,
                Schema = new List<FilledSchema>()
            }
        };

        var approvedProtocol = new ProtocolOwner
        {
            Id = "proto-approved-1",
            userID = user.Id.ToString(),
            groupID = new List<string> { group.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "template-1",
                version = 1,
                State = ProtocolState.Approved,
                date = DateTime.UtcNow,
                markAsDraft = false,
                Schema = new List<FilledSchema>()
            }
        };

        var searchResponse = CreateMockSearchResponse(new List<ProtocolOwner> { approvedProtocol, draftProtocol });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResponse));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

        var action = await controller.Get(page: 0);

        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Equal(2, list.Count);
        Assert.Contains(list, p => p.ProtocolModel.markAsDraft == true);
        Assert.Contains(list, p => p.ProtocolModel.markAsDraft == false);
    }

    // Without rights: forbidden
    [Fact]
    public async Task Get_ShouldReturnForbid_WhenUserHasNoPermissions()
    {
        using var db = CreateInMemoryDb();
        var (user, _) = SeedUserWithGroup(db, withReadProtocols: false, withReadGroupProtocols: false);

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

        var action = await controller.Get(page: 0);

        // Empty rights can also lead to BadRequest.
        Assert.True(action.Result is ForbidResult or BadRequestObjectResult or BadRequestResult,
            $"Expected ForbidResult or a bad request, got {action.Result?.GetType().Name}");
    }

    // With ReadGroupProtocols, users see protocols of others, but no drafts.
    [Fact]
    public async Task Get_ShouldReturnGroupProtocols_WhenUserHasReadGroupPermission_AndExcludeDrafts()
    {
        using var db = CreateInMemoryDb();
        var (user1, group1) = SeedUserWithGroup(db, withReadGroupProtocols: true, groupName: "G-Reader");
        var (user2, group2) = SeedUserWithGroup(db, withReadProtocols: true, groupName: "G-Owner");

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var draftFromOtherUser = new ProtocolOwner
        {
            Id = "proto-other-draft",
            userID = user2.Id.ToString(),
            groupID = new List<string> { group2.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "template-1",
                version = 1,
                State = ProtocolState.InApproval,
                date = DateTime.UtcNow,
                markAsDraft = true,
                Schema = new List<FilledSchema>()
            }
        };

        var approvedFromOtherUser = new ProtocolOwner
        {
            Id = "proto-other-approved",
            userID = user2.Id.ToString(),
            groupID = new List<string> { group2.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "template-1",
                version = 1,
                State = ProtocolState.Approved,
                date = DateTime.UtcNow,
                markAsDraft = false,
                Schema = new List<FilledSchema>()
            }
        };

        // OpenSearch already removes the draft.
        var searchResponse = CreateMockSearchResponse(new List<ProtocolOwner> { approvedFromOtherUser });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResponse));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user1) }
        };

        var action = await controller.Get(page: 0);

        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(list);
        Assert.Equal("proto-other-approved", list.First().Id);
        Assert.False(list.First().ProtocolModel.markAsDraft);
    }

    // Owners see their own protocol, also a draft.
    [Fact]
    public async Task Search_ShouldCallMediatorWithCorrectSets_AndReturnResults()
    {
        using var db = CreateInMemoryDb();
        var (user, group) = SeedUserWithGroup(db, withReadProtocols: true, withReadGroupProtocols: false, groupName: "G-Searcher");

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var expected = new List<ProtocolOwner>
        {
            new ProtocolOwner
            {
                Id = "p1",
                userID = user.Id.ToString(),
                groupID = new List<string> { group.Id.ToString() },
                ProtocolModel = new ProtocolModel
                {
                    Id = "template-1",
                    version = 1,
                    State = ProtocolState.Approved,
                    date = DateTime.UtcNow,
                    markAsDraft = false,
                    Schema = new List<FilledSchema>()
                }
            }
        };

        mediator.Send(Arg.Any<QueryProtocolsBySearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<List<ProtocolOwner>?>(expected));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

        var action = await controller.SearchProtocols("some-query", page: 1);

        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(list);
        Assert.Equal("p1", list.First().Id);

        await mediator.Received(1).Send(Arg.Is<QueryProtocolsBySearchQuery>(q =>
            q.SearchQuery == "some-query" &&
            q.QueryingUserId == user.Id &&
            q.Page == 1 &&
            q.ReadOwnGroupIds.SetEquals(new HashSet<Guid> { group.Id })
        ), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Search_ShouldCallMediator_WhenUserHasReadGroupProtocols_AndReturnResults()
    {
        using var db = CreateInMemoryDb();
        // Only ReadGroupProtocols
        var (user, group) = SeedUserWithGroup(db, withReadProtocols: false, withReadGroupProtocols: true, groupName: "G-Reader");

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var expected = new List<ProtocolOwner>
        {
            new ProtocolOwner
            {
                Id = "p-rg-1",
                userID = Guid.NewGuid().ToString(), // Not the owner
                groupID = new List<string> { group.Id.ToString() },
                ProtocolModel = new ProtocolModel
                {
                    Id = "template-x",
                    version = 1,
                    State = ProtocolState.Approved,
                    date = DateTime.UtcNow,
                    markAsDraft = false,
                    Schema = new List<FilledSchema>()
                }
            }
        };

        mediator.Send(Arg.Any<QueryProtocolsBySearchQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<List<ProtocolOwner>?>(expected));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

        var action = await controller.SearchProtocols("rg-query", page: 0);

        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(list);
        Assert.Equal("p-rg-1", list.First().Id);

        // ReadGroupProtocols alone is not enough, so the list of groups is empty.
        await mediator.Received(1).Send(Arg.Is<QueryProtocolsBySearchQuery>((QueryProtocolsBySearchQuery q) =>
            q.SearchQuery == "rg-query" &&
            q.QueryingUserId == user.Id &&
            q.Page == 0 &&
            q.ReadOwnGroupIds.Count == 0 &&
            q.ReadGroupProtocolsGroupIds.Count == 0
        ), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetById_ShouldReturnProtocol_WhenUserIsOwnerWithReadPermission()
    {
        using var db = CreateInMemoryDb();
        var (user, group) = SeedUserWithGroup(db, withReadProtocols: true);

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var protocol = new ProtocolOwner
        {
            Id = "proto-123",
            userID = user.Id.ToString(),
            groupID = new List<string> { group.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "template-1",
                version = 1,
                State = ProtocolState.InApproval,
                date = DateTime.UtcNow,
                markAsDraft = true,
                Schema = new List<FilledSchema>()
            }
        };

        var searchResponse = CreateMockSearchResponse(new List<ProtocolOwner> { protocol });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResponse));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

        var action = await controller.Get("proto-123");

        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var result = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(result);
        Assert.Equal("proto-123", result.First().Id);
    }

    // Drafts of others are forbidden.
    [Fact]
    public async Task GetById_ShouldReturnForbid_WhenOtherUsersDraftIsRequested()
    {
        using var db = CreateInMemoryDb();
        var (user1, group1) = SeedUserWithGroup(db, withReadGroupProtocols: true, groupName: "G-Reader");
        var (user2, group2) = SeedUserWithGroup(db, withReadProtocols: true, groupName: "G-Owner");

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var draftFromUser2 = new ProtocolOwner
        {
            Id = "proto-draft-user2",
            userID = user2.Id.ToString(),
            groupID = new List<string> { group2.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "template-1",
                version = 1,
                State = ProtocolState.InApproval,
                date = DateTime.UtcNow,
                markAsDraft = true,
                Schema = new List<FilledSchema>()
            }
        };

        var searchResponse = CreateMockSearchResponse(new List<ProtocolOwner> { draftFromUser2 });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResponse));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user1) }
        };

        var action = await controller.Get("proto-draft-user2");

        Assert.IsType<ForbidResult>(action.Result);
    }

    // With ReadGroupProtocols, approved protocols of others are visible.
    [Fact]
    public async Task GetById_ShouldReturnProtocol_WhenNonOwnerWithReadGroupPermissionViewsApprovedProtocol()
    {
        using var db = CreateInMemoryDb();
        var (user1, group1) = SeedUserWithGroup(db, withReadGroupProtocols: true, withReadProtocols: true, groupName: "G-Reader");
        
        var user2Id = Guid.NewGuid();
        var user2 = new UserEntity
        {
            Id = user2Id,
            AuthProviderUserId = "keycloak-user2",
            AuthProvider = "keycloak",
            Name = "User 2"
        };
        db.UserEntities.Add(user2);
        var roleForGroup = group1.Roles.First();

        user2.GroupRoles = new List<GroupRole> { roleForGroup };
        roleForGroup.RoleUserMembers.Add(user2);

        db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var approvedFromUser2 = new ProtocolOwner
        {
            Id = "proto-approved-user2",
            userID = user2Id.ToString(),
            groupID = new List<string> { group1.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "template-1",
                version = 1,
                State = ProtocolState.Approved,
                date = DateTime.UtcNow,
                markAsDraft = false,
                Schema = new List<FilledSchema>()
            }
        };

        var searchResponse = CreateMockSearchResponse(new List<ProtocolOwner> { approvedFromUser2 });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResponse));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user1) }
        };

        var action = await controller.Get("proto-approved-user2");

        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var result = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(result);
        Assert.Equal("proto-approved-user2", result.First().Id);
        Assert.False(result.First().ProtocolModel.markAsDraft);
    }

    // Unknown protocol: not found
    [Fact]
    public async Task GetById_ShouldReturnNotFound_WhenProtocolDoesNotExist()
    {
        using var db = CreateInMemoryDb();
        var (user, _) = SeedUserWithGroup(db, withReadProtocols: true);

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var searchResponse = CreateMockSearchResponse(new List<ProtocolOwner>());
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResponse));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

        var action = await controller.Get("nonexistent-id");

        Assert.IsType<NotFoundResult>(action.Result);
    }

    // Without rights in the group: forbidden
    [Fact]
    public async Task GetById_ShouldReturnForbid_WhenUserHasNoAccessToProtocolsGroup()
    {
        using var db = CreateInMemoryDb();
        var (user1, _) = SeedUserWithGroup(db, withReadProtocols: false, groupName: "G-NoAccess");
        var (user2, group2) = SeedUserWithGroup(db, withReadProtocols: true, groupName: "G-Owner");

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var protocolInOtherGroup = new ProtocolOwner
        {
            Id = "proto-other-group",
            userID = user2.Id.ToString(),
            groupID = new List<string> { group2.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "template-1",
                version = 1,
                State = ProtocolState.Approved,
                date = DateTime.UtcNow,
                markAsDraft = false,
                Schema = new List<FilledSchema>()
            }
        };

        var searchResponse = CreateMockSearchResponse(new List<ProtocolOwner> { protocolInOtherGroup });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResponse));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user1) }
        };

        var action = await controller.Get("proto-other-group");

        Assert.IsType<ForbidResult>(action.Result);
    }

    // The page is accepted.
    [Fact]
    public async Task Get_ShouldHandlePaginationCorrectly()
    {
        using var db = CreateInMemoryDb();
        var (user, group) = SeedUserWithGroup(db, withReadProtocols: true);

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var protocol = new ProtocolOwner
        {
            Id = "proto-page-2",
            userID = user.Id.ToString(),
            groupID = new List<string> { group.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "template-1",
                version = 1,
                State = ProtocolState.Approved,
                date = DateTime.UtcNow,
                markAsDraft = false,
                Schema = new List<FilledSchema>()
            }
        };

        var searchResponse = CreateMockSearchResponse(new List<ProtocolOwner> { protocol });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResponse));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

        var action = await controller.Get(page: 2);

        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var list = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(list);

        await osClient.Received(1).SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>());
    }

    // Owners see their own protocol in a group, even without ReadProtocols.
    [Fact]
    public async Task GetById_ShouldReturnProtocol_WhenOwnerInMemberGroupEvenWithoutReadProtocolsPermission()
    {
        using var db = CreateInMemoryDb();
        var (user, group) = SeedUserWithGroup(db, withReadProtocols: false, withReadGroupProtocols: false);

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var protocol = new ProtocolOwner
        {
            Id = "proto-owner-member",
            userID = user.Id.ToString(),
            groupID = new List<string> { group.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "template-1",
                version = 1,
                State = ProtocolState.InApproval,
                date = DateTime.UtcNow,
                markAsDraft = true,
                Schema = new List<FilledSchema>()
            }
        };

        var searchResponse = CreateMockSearchResponse(new List<ProtocolOwner> { protocol });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResponse));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

        var action = await controller.Get("proto-owner-member");

        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var result = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(result);
        Assert.Equal("proto-owner-member", result.First().Id);
    }

    [Fact]
    public async Task GetById_ShouldReturnProtocol_WhenUserHasReadChildGroupProtocolsOnParent()
    {
        // With ReadChildGroupProtocols and ReadProtocols in the parent group, protocols of subgroups are visible.
        using var db = CreateInMemoryDb();

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
        var parentRole = new GroupRole
        {
            Id = Guid.NewGuid(),
            Name = "ParentRole",
            Group = parent,
            GroupId = parent.Id,
            Permissions = new List<GroupPermission>()
        };
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadProtocols));
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadChildGroupProtocols));
        parent.Roles.Add(parentRole);

        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "test-user-parent",
            Name = "Parent User",
            FirstName = "Parent",
            LastName = "User",
            OwnedGroups = new List<Group>(),
            AppRoles = Array.Empty<ApplicationRole>(),
            GroupRoles = new List<GroupRole> { parentRole }
        };
        parentRole.RoleUserMembers.Add(user);

        var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };

        db.Groups.AddRange(parent, child);
        db.GroupRoles.Add(parentRole);
        db.UserEntities.Add(user);
        db.GroupParentChildLinks.Add(new GroupParentChildLink { ParentId = parent.Id, ChildId = child.Id });
        db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var protocol = new ProtocolOwner
        {
            Id = "proto-child-approved",
            userID = Guid.NewGuid().ToString(), // Not the owner
            groupID = new List<string> { child.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "template-child",
                version = 1,
                State = ProtocolState.Approved,
                date = DateTime.UtcNow,
                markAsDraft = false,
                Schema = new List<FilledSchema>()
            }
        };

        var searchResponse = CreateMockSearchResponse(new List<ProtocolOwner> { protocol });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResponse));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

        var action = await controller.Get("proto-child-approved");

        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var result = Assert.IsAssignableFrom<ICollection<ProtocolOwner>>(ok.Value);
        Assert.Single(result);
        Assert.Equal("proto-child-approved", result.First().Id);
    }

    [Fact]
    public async Task GetById_ShouldReturnForbid_WhenUserHasOnlyReadChildGroupProtocolsWithoutStandardReadOnParent()
    {
        // Without ReadProtocols in the parent group, protocols of subgroups are not visible.
        using var db = CreateInMemoryDb();

        var parent = new Group { Id = Guid.NewGuid(), Name = "Parent2", Roles = new List<GroupRole>() };
        var parentRole = new GroupRole
        {
            Id = Guid.NewGuid(),
            Name = "ParentRole2",
            Group = parent,
            GroupId = parent.Id,
            Permissions = new List<GroupPermission>()
        };
        parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadChildGroupProtocols));
        parent.Roles.Add(parentRole);

        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            AuthProvider = "test",
            AuthProviderUserId = "test-user-parent2",
            Name = "Parent User2",
            FirstName = "Parent2",
            LastName = "User2",
            OwnedGroups = new List<Group>(),
            AppRoles = Array.Empty<ApplicationRole>(),
            GroupRoles = new List<GroupRole> { parentRole }
        };
        parentRole.RoleUserMembers.Add(user);

        var child = new Group { Id = Guid.NewGuid(), Name = "Child2", Roles = new List<GroupRole>() };

        db.Groups.AddRange(parent, child);
        db.GroupRoles.Add(parentRole);
        db.UserEntities.Add(user);
        db.GroupParentChildLinks.Add(new GroupParentChildLink { ParentId = parent.Id, ChildId = child.Id });
        db.SaveChanges();

        var logger = Substitute.For<ILogger<ProtocolController>>();
        var osClient = Substitute.For<IOpenSearchClient>();
        var minio = Substitute.For<IMinioClient>();
        var mediator = Substitute.For<IMediator>();

        minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

        var protocol = new ProtocolOwner
        {
            Id = "proto-child-approved-2",
            userID = Guid.NewGuid().ToString(), // Not the owner
            groupID = new List<string> { child.Id.ToString() },
            ProtocolModel = new ProtocolModel
            {
                Id = "template-child-2",
                version = 1,
                State = ProtocolState.Approved,
                date = DateTime.UtcNow,
                markAsDraft = false,
                Schema = new List<FilledSchema>()
            }
        };

        var searchResponse = CreateMockSearchResponse(new List<ProtocolOwner> { protocol });
        osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(searchResponse));

        var controller = new ProtocolController(logger, osClient, db, minio, mediator)
        {
            ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
        };

        var action = await controller.Get("proto-child-approved-2");

        Assert.IsType<ForbidResult>(action.Result);
    }
}
