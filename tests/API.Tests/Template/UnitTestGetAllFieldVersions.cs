using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using API.Controllers;
using API.Data;
using API.Queries;
using HVO.Domain;
using HVO.Domain.Data;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Minio.DataModel;
using Minio.DataModel.Args;
using Minio.Exceptions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenSearch.Client;
using Xunit;

namespace API.Tests.Template
{
    public class UnitTestGetAllFieldVersions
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

        private static (UserEntity user, Group group) SeedUserWithGroup(
            ApplicationDbContext db, bool grantReadStatistics = false)
        {
            var group = new Group { Id = Guid.NewGuid(), Name = "G", Roles = new List<GroupRole>() };
            var role = new GroupRole
            {
                Id = Guid.NewGuid(),
                Name = "Role",
                Group = group,
                GroupId = group.Id,
                Permissions = new List<GroupPermission>()
            };

            if (grantReadStatistics)
            {
                role.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadStatistics));
            }

            group.Roles.Add(role);

            var user = new UserEntity
            {
                Id = Guid.NewGuid(),
                AuthProvider = "test",
                AuthProviderUserId = "u1",
                Name = "User",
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

        private static TemplateController CreateController(
            ApplicationDbContext db,
            UserEntity user,
            IOpenSearchClient osClient,
            Minio.IMinioClient minio,
            IMediator mediator)
        {
            var logger = Substitute.For<ILogger<TemplateController>>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>())
                .Returns(Task.FromResult(true));

            return new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };
        }

        private static void SetupCurrentTemplateSearch(IOpenSearchClient osClient, TemplateOwner current)
        {
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(current.Id);
            hit.Source.Returns(current);

            var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
            resp.IsValid.Returns(true);
            resp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            resp.Documents.Returns(new List<TemplateOwner> { current });

            osClient.SearchAsync(
                    Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));
        }

        // Like MinIO if there is no object with the version in its name.
        private static void SetupNoVersionedObjects(IMediator mediator)
        {
            mediator.Send(Arg.Is<QueryArchivedTemplate>(q => q.VersionId == null), Arg.Any<CancellationToken>())
                .ThrowsAsync(new ObjectNotFoundException("not found"));
        }

        private static async IAsyncEnumerable<Item> ToAsyncEnumerable(IEnumerable<Item> items)
        {
            foreach (var item in items)
            {
                yield return item;
            }

            await Task.CompletedTask;
        }

        private static Element MakeElement(
            string id, string name, string type,
            List<string>? options = null, bool? ownText = null) =>
            new() { ID = id, Name = name, Type = type, Options = options, OwnText = ownText };

        private static TemplateOwner MakeTemplate(
            string id, int version, IReadOnlyList<string>? groupIds, params Element[] elements) =>
            new()
            {
                Id = id,
                userID = "other",
                groupID = groupIds?.ToList() ?? new List<string>(),
                version = version,
                templateModel = new TemplateModel
                {
                    Name = "T",
                    Schema = new List<Schema>
                    {
                        new() { Name = "Schema", Elements = elements.ToList() }
                    }
                }
            };

        [Fact]
        public async Task ReturnsNotFound_WhenTemplateDoesNotExist()
        {
            using var db = CreateInMemoryDb();
            var (user, _) = SeedUserWithGroup(db, grantReadStatistics: true);

            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();

            var emptyResp = Substitute.For<ISearchResponse<TemplateOwner>>();
            emptyResp.IsValid.Returns(true);
            emptyResp.Hits.Returns(new List<IHit<TemplateOwner>>());
            osClient.SearchAsync(
                    Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(emptyResp));

            var controller = CreateController(db, user, osClient, minio, mediator);

            var action = await controller.GetAllFieldVersions("missing", ct: CancellationToken.None);

            Assert.IsType<NotFoundObjectResult>(action.Result);
        }

        [Fact]
        public async Task ReturnsForbid_WhenUserHasNoAccess()
        {
            using var db = CreateInMemoryDb();
            var (user, _) = SeedUserWithGroup(db, grantReadStatistics: false);

            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();

            var current = MakeTemplate("t1", 1, null, MakeElement("f1", "Feld 1", "Text"));
            SetupCurrentTemplateSearch(osClient, current);

            var controller = CreateController(db, user, osClient, minio, mediator);

            var action = await controller.GetAllFieldVersions("t1", ct: CancellationToken.None);

            Assert.IsType<ForbidResult>(action.Result);
        }

        [Fact]
        public async Task ReturnsOk_ViaAdminReadStatisticsBypass_EvenWithoutGroupMembership()
        {
            using var db = CreateInMemoryDb();

            // With this right in the app role, all groups are visible.
            var appRole = new ApplicationRole
            {
                Id = Guid.NewGuid(),
                Name = "StatApp",
                Permissions = new List<ApplicationPermission>
                {
                    new(PermissionIdentifiers.ReadStatistics)
                }
            };
            var user = new UserEntity
            {
                Id = Guid.NewGuid(),
                AuthProvider = "test",
                AuthProviderUserId = "admin1",
                Name = "Admin",
                OwnedGroups = new List<Group>(),
                AppRoles = new List<ApplicationRole> { appRole },
                GroupRoles = new List<GroupRole>()
            };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();

            // The user is not a member of this group.
            var current = MakeTemplate(
                "t1", 0, new List<string> { Guid.NewGuid().ToString() },
                MakeElement("f1", "Feld 1", "Text"));
            SetupCurrentTemplateSearch(osClient, current);

            minio.ListObjectsEnumAsync(Arg.Any<ListObjectsArgs>(), Arg.Any<CancellationToken>())
                .Returns(ToAsyncEnumerable(Array.Empty<Item>()));
            SetupNoVersionedObjects(mediator);

            var controller = CreateController(db, user, osClient, minio, mediator);

            var action = await controller.GetAllFieldVersions("t1", ct: CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var fields = Assert.IsAssignableFrom<ICollection<TemplateController.FieldAllVersionsDto>>(ok.Value);
            Assert.Single(fields);
        }

        [Fact]
        public async Task MergesFieldsAcrossVersions_AndMarksActiveInCurrentVersion()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantReadStatistics: true);
            var groupIds = new List<string> { group.Id.ToString() };

            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();

            // The field "old" is removed later.
            var v0 = MakeTemplate("t1", 0, groupIds,
                MakeElement("old", "Altes Feld", "Text"),
                MakeElement("stable", "Stabiles Feld (v0-Name)", "Text"));

            // "old" was removed, "stable" got a new name and "new" was added.
            var v1 = MakeTemplate("t1", 1, groupIds,
                MakeElement("stable", "Stabiles Feld (v1-Name)", "Text"),
                MakeElement("new", "Neues Feld", "Number"));

            SetupCurrentTemplateSearch(osClient, v1);

            minio.ListObjectsEnumAsync(Arg.Any<ListObjectsArgs>(), Arg.Any<CancellationToken>())
                .Returns(ToAsyncEnumerable(new[]
                {
                    new Item { Key = "t1", VersionId = "ver-0" },
                    new Item { Key = "t1", VersionId = "ver-1" }
                }));

            mediator.Send(Arg.Is<QueryArchivedTemplate>(q => q.VersionId == "ver-0"), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new Tuple<TemplateOwner?, ObjectStat>(v0, null!)));
            mediator.Send(Arg.Is<QueryArchivedTemplate>(q => q.VersionId == "ver-1"), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new Tuple<TemplateOwner?, ObjectStat>(v1, null!)));

            var controller = CreateController(db, user, osClient, minio, mediator);

            var action = await controller.GetAllFieldVersions("t1", ct: CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var fields = Assert.IsAssignableFrom<ICollection<TemplateController.FieldAllVersionsDto>>(ok.Value)
                .ToDictionary(f => f.Id, StringComparer.Ordinal);

            Assert.Equal(3, fields.Count);

            var old = fields["old"];
            Assert.False(old.ActiveInCurrentVersion);
            Assert.Equal(0, old.FirstSeenVersion);
            Assert.Equal(0, old.LastSeenVersion);

            var stable = fields["stable"];
            Assert.True(stable.ActiveInCurrentVersion);
            Assert.Equal(0, stable.FirstSeenVersion);
            Assert.Equal(1, stable.LastSeenVersion);
            Assert.Equal("Stabiles Feld (v1-Name)", stable.Name); // The newer version counts

            var newField = fields["new"];
            Assert.True(newField.ActiveInCurrentVersion);
            Assert.Equal(1, newField.FirstSeenVersion);
            Assert.Equal(1, newField.LastSeenVersion);

            // Without purpose=search, options and OwnText are not returned.
            Assert.Null(old.Options);
            Assert.Null(old.OwnText);
            Assert.Null(stable.Options);
            Assert.Null(stable.OwnText);
        }

        [Fact]
        public async Task Search_CollectsOptionsUnionAcrossVersions_AndOwnTextOr()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantReadStatistics: true);
            var groupIds = new List<string> { group.Id.ToString() };

            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();

            // The option "Sonstiges" is removed later. OwnText is not set.
            var v0 = MakeTemplate("t1", 0, groupIds,
                MakeElement("vehicle", "Fahrzeugtyp", "singleselect",
                    options: new List<string> { "PKW", "LKW", "Sonstiges" }, ownText: false));

            // "Sonstiges" was removed, "Transporter" was added and OwnText is now true.
            var v1 = MakeTemplate("t1", 1, groupIds,
                MakeElement("vehicle", "Fahrzeugtyp", "singleselect",
                    options: new List<string> { "PKW", "LKW", "Transporter" }, ownText: true),
                MakeElement("plain", "Reiner Text", "Text"));

            SetupCurrentTemplateSearch(osClient, v1);

            minio.ListObjectsEnumAsync(Arg.Any<ListObjectsArgs>(), Arg.Any<CancellationToken>())
                .Returns(ToAsyncEnumerable(new[]
                {
                    new Item { Key = "t1", VersionId = "ver-0" },
                    new Item { Key = "t1", VersionId = "ver-1" }
                }));

            mediator.Send(Arg.Is<QueryArchivedTemplate>(q => q.VersionId == "ver-0"), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new Tuple<TemplateOwner?, ObjectStat>(v0, null!)));
            mediator.Send(Arg.Is<QueryArchivedTemplate>(q => q.VersionId == "ver-1"), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new Tuple<TemplateOwner?, ObjectStat>(v1, null!)));

            var controller = CreateController(db, user, osClient, minio, mediator);

            var action = await controller.GetAllFieldVersions(
                "t1", purpose: TemplateController.FieldVersionsPurpose.Search, ct: CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var fields = Assert.IsAssignableFrom<ICollection<TemplateController.FieldAllVersionsDto>>(ok.Value)
                .ToDictionary(f => f.Id, StringComparer.Ordinal);

            var vehicle = fields["vehicle"];
            // The options of both versions, also the removed one
            Assert.Equal(new[] { "PKW", "LKW", "Sonstiges", "Transporter" }, vehicle.Options);
            // True, because one version allows it
            Assert.True(vehicle.OwnText);

            var plain = fields["plain"];
            Assert.Null(plain.Options); // This field has no options
            Assert.False(plain.OwnText); // False, not null
        }

        [Fact]
        public async Task FallsBackToCurrentVersion_WhenNoMinioHistoryFound()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantReadStatistics: true);

            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();

            var current = MakeTemplate(
                "t1", 0, new List<string> { group.Id.ToString() },
                MakeElement("f1", "Feld 1", "Text"));
            SetupCurrentTemplateSearch(osClient, current);

            minio.ListObjectsEnumAsync(Arg.Any<ListObjectsArgs>(), Arg.Any<CancellationToken>())
                .Returns(ToAsyncEnumerable(Array.Empty<Item>()));
            SetupNoVersionedObjects(mediator);

            var controller = CreateController(db, user, osClient, minio, mediator);

            var action = await controller.GetAllFieldVersions("t1", ct: CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var fields = Assert.IsAssignableFrom<ICollection<TemplateController.FieldAllVersionsDto>>(ok.Value);

            var field = Assert.Single(fields);
            Assert.Equal("f1", field.Id);
            Assert.True(field.ActiveInCurrentVersion);
        }
    }
}
