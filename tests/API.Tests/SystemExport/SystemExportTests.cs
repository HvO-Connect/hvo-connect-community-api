using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using API.Commands;
using API.Commands.Handlers;
using API.Controllers;
using API.Controllers.RequestTypes;
using API.Data;
using API.Models;
using API.Queries;
using API.Queries.Handlers;
using API.Services.Export;
using HVO.Domain.Data;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace API.Tests.SystemExport;

public class DeleteSystemExportCommandHandlerTests
{
    private static ILogger<DeleteSystemExportCommandHandler> Logger()
        => Substitute.For<ILogger<DeleteSystemExportCommandHandler>>();

    [Fact]
    public async Task Handle_DeletesObject_ReturnsTrue()
    {
        var storage = Substitute.For<IExportStorageService>();
        storage.DeleteObjectAsync("export-123.zip", Arg.Any<CancellationToken>())
               .Returns(Task.CompletedTask);

        var handler = new DeleteSystemExportCommandHandler(storage, Logger());
        var result = await handler.Handle(new DeleteSystemExportCommand("export-123.zip"), CancellationToken.None);

        Assert.True(result);
        await storage.Received(1).DeleteObjectAsync("export-123.zip", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_StorageThrows_ReturnsFalse()
    {
        var storage = Substitute.For<IExportStorageService>();
        storage.DeleteObjectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
               .ThrowsAsync(new InvalidOperationException("MinIO unavailable"));

        var handler = new DeleteSystemExportCommandHandler(storage, Logger());
        var result = await handler.Handle(new DeleteSystemExportCommand("export-bad.zip"), CancellationToken.None);

        Assert.False(result);
    }
}

public class ListSystemExportsQueryHandlerTests
{
    [Fact]
    public async Task Handle_NoFilter_ReturnsAllExports()
    {
        var exports = new List<ExportMetaDto>
        {
            new("export-a.zip", "user-1", DateTimeOffset.UtcNow, "groups", null, null, "users groups", "completed", 1000),
            new("export-b.zip", "user-2", DateTimeOffset.UtcNow, "all",    null, null, "users groups protocols templates", "completed", 5000),
        };

        var storage = Substitute.For<IExportStorageService>();
        storage.ListObjectsAsync(null, Arg.Any<CancellationToken>()).Returns(exports);

        var handler = new ListSystemExportsQueryHandler(storage);
        var result = await handler.Handle(new ListSystemExportsQuery(null), CancellationToken.None);

        Assert.Equal(2, result.Count);
        await storage.Received(1).ListObjectsAsync(null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WithOwnerFilter_ForwardsFilterToStorage()
    {
        var storage = Substitute.For<IExportStorageService>();
        storage.ListObjectsAsync("user-42", Arg.Any<CancellationToken>())
               .Returns(new List<ExportMetaDto>());

        var handler = new ListSystemExportsQueryHandler(storage);
        await handler.Handle(new ListSystemExportsQuery("user-42"), CancellationToken.None);

        await storage.Received(1).ListObjectsAsync("user-42", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_EmptyStorage_ReturnsEmptyList()
    {
        var storage = Substitute.For<IExportStorageService>();
        storage.ListObjectsAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
               .Returns(new List<ExportMetaDto>());

        var handler = new ListSystemExportsQueryHandler(storage);
        var result = await handler.Handle(new ListSystemExportsQuery(null), CancellationToken.None);

        Assert.Empty(result);
    }
}

public class SystemExportControllerTests
{
    private static ApplicationDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(opts);
    }

    private static UserEntity CreateUser(ApplicationDbContext db, bool withExportPermission = false)
    {
        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            Name = "testuser",
            Email = "test@example.com",
            AuthProvider = "keycloak",
            AuthProviderUserId = Guid.NewGuid().ToString(),
            HiorgGroupNames = [],
            HiOrgPermissions = [],
        };

        if (withExportPermission)
        {
            var role = new ApplicationRole
            {
                Id = Guid.NewGuid(),
                Name = "ExportAdmin",
                Permissions = [new ApplicationPermission(PermissionIdentifiers.SystemExport)],
            };
            user.AppRoles = [role];
        }

        db.UserEntities.Add(user);
        db.SaveChanges();
        return user;
    }

    private static DefaultHttpContext HttpContextFor(UserEntity user)
    {
        var ctx = new DefaultHttpContext();
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
        ], "TestAuth");
        ctx.User = new ClaimsPrincipal(identity);
        return ctx;
    }

    private static SystemExportController CreateController(
        ApplicationDbContext db,
        UserEntity user,
        IMediator? mediator = null,
        IExportStorageService? storage = null)
    {
        mediator ??= Substitute.For<IMediator>();
        storage  ??= Substitute.For<IExportStorageService>();

        var ctrl = new SystemExportController(
            mediator,
            db,
            storage,
            Substitute.For<ILogger<SystemExportController>>());

        ctrl.ControllerContext = new ControllerContext
        {
            HttpContext = HttpContextFor(user),
        };
        return ctrl;
    }

    [Fact]
    public async Task ListExports_AdminUser_ForwardsNullFilter()
    {
        var db = CreateDb();
        var admin = CreateUser(db, withExportPermission: true);
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<ListSystemExportsQuery>(), Arg.Any<CancellationToken>())
                .Returns(new List<ExportMetaDto>());

        var ctrl = CreateController(db, admin, mediator);
        var result = await ctrl.ListExports();

        var ok = Assert.IsType<Ok<List<ExportMetaDto>>>(result.Result);
        Assert.NotNull(ok.Value);

        // Admins see all exports.
        await mediator.Received(1).Send(
            Arg.Is<ListSystemExportsQuery>(q => q.OwnerIdFilter == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListExports_RegularUser_ForwardsOwnerId()
    {
        var db = CreateDb();
        var user = CreateUser(db, withExportPermission: false);
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<ListSystemExportsQuery>(), Arg.Any<CancellationToken>())
                .Returns(new List<ExportMetaDto>());

        var ctrl = CreateController(db, user, mediator);
        await ctrl.ListExports();

        // Other users only see their own exports.
        await mediator.Received(1).Send(
            Arg.Is<ListSystemExportsQuery>(q => q.OwnerIdFilter == user.Id.ToString()),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StartExport_ValidGroupsScope_ReturnsOk()
    {
        var db = CreateDb();
        var user = CreateUser(db, withExportPermission: true);
        var mediator = Substitute.For<IMediator>();
        var expected = new ExportMetaDto("export-x.zip", user.Id.ToString(),
            DateTimeOffset.UtcNow, "groups", null, null, "users groups", "completed", 100);
        mediator.Send(Arg.Any<StartSystemExportCommand>(), Arg.Any<CancellationToken>())
                .Returns(expected);

        var ctrl = CreateController(db, user, mediator);
        var body = new StartSystemExportRequest("groups", null, null, true, true);
        var result = await ctrl.StartExport(body);

        var ok = Assert.IsType<Ok<ExportMetaDto>>(result.Result);
        Assert.Equal("export-x.zip", ok.Value!.ObjectName);
    }

    [Fact]
    public async Task StartExport_InvalidScope_ReturnsProblem()
    {
        var db = CreateDb();
        var user = CreateUser(db, withExportPermission: true);
        var ctrl = CreateController(db, user);

        var body = new StartSystemExportRequest("invalid_scope", null, null, null, null);
        var result = await ctrl.StartExport(body);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Fact]
    public async Task StartExport_AllScope_IsAccepted()
    {
        var db = CreateDb();
        var user = CreateUser(db, withExportPermission: true);
        var mediator = Substitute.For<IMediator>();
        var expected = new ExportMetaDto("export-all.zip", user.Id.ToString(),
            DateTimeOffset.UtcNow, "all", null, null, "users groups protocols templates", "completed", 9999);
        mediator.Send(Arg.Any<StartSystemExportCommand>(), Arg.Any<CancellationToken>())
                .Returns(expected);

        var ctrl = CreateController(db, user, mediator);
        var result = await ctrl.StartExport(new StartSystemExportRequest("all", null, null, null, null));

        var ok = Assert.IsType<Ok<ExportMetaDto>>(result.Result);
        Assert.Equal("all", ok.Value!.Scope);
    }

    [Fact]
    public async Task StartExport_HandlerThrows_ReturnsProblem500()
    {
        var db = CreateDb();
        var user = CreateUser(db, withExportPermission: true);
        var mediator = Substitute.For<IMediator>();
        mediator.Send(Arg.Any<StartSystemExportCommand>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new InvalidOperationException("storage error"));

        var ctrl = CreateController(db, user, mediator);
        var result = await ctrl.StartExport(new StartSystemExportRequest("groups", null, null, null, null));

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status500InternalServerError, problem.StatusCode);
    }

    [Fact]
    public async Task DeleteExport_AdminUser_CanDeleteAnyExport()
    {
        var db = CreateDb();
        var admin = CreateUser(db, withExportPermission: true);
        var storage = Substitute.For<IExportStorageService>();
        var mediator = Substitute.For<IMediator>();

        // The owner is not checked for admins.
        storage.GetObjectTagsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
               .Returns(new Dictionary<string, string>());
        mediator.Send(Arg.Any<DeleteSystemExportCommand>(), Arg.Any<CancellationToken>())
                .Returns(true);

        var ctrl = CreateController(db, admin, mediator, storage);
        var result = await ctrl.DeleteExport("export-any.zip");

        Assert.IsType<Ok>(result.Result);
    }

    [Fact]
    public async Task DeleteExport_OwnerUser_CanDeleteOwnExport()
    {
        var db = CreateDb();
        var owner = CreateUser(db, withExportPermission: false);
        var storage = Substitute.For<IExportStorageService>();
        var mediator = Substitute.For<IMediator>();

        storage.GetObjectTagsAsync("export-mine.zip", Arg.Any<CancellationToken>())
               .Returns(new Dictionary<string, string>
               {
                   ["ownerId"] = owner.Id.ToString(),
               });
        mediator.Send(Arg.Any<DeleteSystemExportCommand>(), Arg.Any<CancellationToken>())
                .Returns(true);

        var ctrl = CreateController(db, owner, mediator, storage);
        var result = await ctrl.DeleteExport("export-mine.zip");

        Assert.IsType<Ok>(result.Result);
    }

    [Fact]
    public async Task DeleteExport_NonOwnerUser_IsForbidden()
    {
        var db = CreateDb();
        var attacker = CreateUser(db, withExportPermission: false);
        var storage = Substitute.For<IExportStorageService>();

        storage.GetObjectTagsAsync("export-other.zip", Arg.Any<CancellationToken>())
               .Returns(new Dictionary<string, string>
               {
                   ["ownerId"] = Guid.NewGuid().ToString(), // Another user
               });

        var ctrl = CreateController(db, attacker, storage: storage);
        var result = await ctrl.DeleteExport("export-other.zip");

        Assert.IsType<ForbidHttpResult>(result.Result);
    }

    [Fact]
    public async Task DeleteExport_HandlerReturnsFalse_ReturnsNotFound()
    {
        var db = CreateDb();
        var admin = CreateUser(db, withExportPermission: true);
        var storage = Substitute.For<IExportStorageService>();
        var mediator = Substitute.For<IMediator>();

        storage.GetObjectTagsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
               .Returns(new Dictionary<string, string>());
        mediator.Send(Arg.Any<DeleteSystemExportCommand>(), Arg.Any<CancellationToken>())
                .Returns(false);

        var ctrl = CreateController(db, admin, mediator, storage);
        var result = await ctrl.DeleteExport("export-gone.zip");

        Assert.IsType<NotFound<string>>(result.Result);
    }
}

public class ImportSystemDataCommandHandlerTests
{
    // Without a real ZIP and other services

    private static ApplicationDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(opts);
    }

    [Fact]
    public async Task Handle_NeitherSourceProvided_ReturnsFail()
    {
        var db = CreateDb();
        var storage = Substitute.For<IExportStorageService>();
        var minio   = Substitute.For<Minio.IMinioClient>();
        var os      = Substitute.For<OpenSearch.Client.IOpenSearchClient>();
        var config  = Substitute.For<Microsoft.Extensions.Configuration.IConfiguration>();

        var handler = new ImportSystemDataCommandHandler(
            db, storage, minio, os,
            Substitute.For<ILogger<ImportSystemDataCommandHandler>>(),
            config);

        var cmd = new ImportSystemDataCommand("PASSWORD", null, null);
        var result = await handler.Handle(cmd, CancellationToken.None);

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task Handle_ObjectNameWithPendingStatus_ReturnsFail()
    {
        var db      = CreateDb();
        var storage = Substitute.For<IExportStorageService>();
        var minio   = Substitute.For<Minio.IMinioClient>();
        var os      = Substitute.For<OpenSearch.Client.IOpenSearchClient>();
        var config  = Substitute.For<Microsoft.Extensions.Configuration.IConfiguration>();

        // Not finished yet
        storage.GetObjectTagsAsync("export-pending.zip", Arg.Any<CancellationToken>())
               .Returns(new Dictionary<string, string>
               {
                   ["status"] = MinioExportStorageService.StatusPending,
               });

        var handler = new ImportSystemDataCommandHandler(
            db, storage, minio, os,
            Substitute.For<ILogger<ImportSystemDataCommandHandler>>(),
            config);

        var cmd = new ImportSystemDataCommand("PASSWORD", "export-pending.zip", null);
        var result = await handler.Handle(cmd, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("pending", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Handle_InvalidBase64Bytes_FailsToOpenZip()
    {
        var db      = CreateDb();
        var storage = Substitute.For<IExportStorageService>();
        var minio   = Substitute.For<Minio.IMinioClient>();
        var os      = Substitute.For<OpenSearch.Client.IOpenSearchClient>();
        var config  = Substitute.For<Microsoft.Extensions.Configuration.IConfiguration>();

        var handler = new ImportSystemDataCommandHandler(
            db, storage, minio, os,
            Substitute.For<ILogger<ImportSystemDataCommandHandler>>(),
            config);

        // Not a ZIP
        var garbage = Encoding.UTF8.GetBytes("not a zip file at all");
        var cmd = new ImportSystemDataCommand("SOMEPASSWORD", null, garbage);
        var result = await handler.Handle(cmd, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("ZIP", result.Error, StringComparison.OrdinalIgnoreCase);
    }
}

public class StartSystemExportCommandTests
{
    [Fact]
    public void BuildIncludedResources_AllIncluded_ContainsExpectedParts()
    {
        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            Name = "u",
            AuthProvider = "keycloak",
            AuthProviderUserId = "kc",
            HiorgGroupNames = [],
            HiOrgPermissions = [],
        };

        var cmd = new StartSystemExportCommand(
            RequestingUser: user,
            Scope: "groups",
            DateFrom: null,
            DateTo: null,
            IncludeProtocols: true,
            IncludeTemplates: true);

        Assert.Equal("groups", cmd.Scope);
        Assert.True(cmd.IncludeProtocols);
        Assert.True(cmd.IncludeTemplates);
    }

    [Fact]
    public void Command_ScopeAll_IsPreservedVerbatim()
    {
        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            Name = "u",
            AuthProvider = "keycloak",
            AuthProviderUserId = "kc",
            HiorgGroupNames = [],
            HiOrgPermissions = [],
        };

        var cmd = new StartSystemExportCommand(user, "all", null, null, false, false);
        Assert.Equal("all", cmd.Scope);
        Assert.False(cmd.IncludeProtocols);
        Assert.False(cmd.IncludeTemplates);
    }
}
