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
using NSubstitute;
using OpenSearch.Client;
using Xunit;

namespace API.Tests.Template
{
    public class UnitTestStandardEndpoints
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

        private static (UserEntity user, Group group) SeedUserWithGroup(ApplicationDbContext db, bool grantReadTemplates = false, bool grantWriteTemplates = false)
        {
            var group = new Group
            {
                Id = Guid.NewGuid(),
                Name = "G",
                Roles = new List<GroupRole>()
            };

            var role = new GroupRole
            {
                Id = Guid.NewGuid(),
                Name = "Role",
                Group = group,
                GroupId = group.Id,
                Permissions = new List<GroupPermission>()
            };

            if (grantReadTemplates) role.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadTemplates));
            if (grantWriteTemplates) role.Permissions.Add(new GroupPermission(PermissionIdentifiers.WriteTemplates));

            group.Roles.Add(role);

            var user = new UserEntity
            {
                Id = Guid.NewGuid(),
                AuthProvider = "test",
                AuthProviderUserId = "u1",
                Name = "User",
                FirstName = "User",
                LastName = "One",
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

        [Fact]
        public async Task Get_ReturnsEmpty_WhenNoAuthorizedGroups()
        {
            using var db = CreateInMemoryDb();
            // Without ReadTemplates
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u2", Name = "NoGroup", GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.Get(osClient);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var docs = Assert.IsAssignableFrom<IEnumerable<TemplateOwner>>(ok.Value);
            Assert.Empty(docs);
        }

        [Fact]
        public async Task Get_ReturnsTemplates_WhenAuthorized()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantReadTemplates: true);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var to = new TemplateOwner { Id = "t1", userID = user.Id.ToString(), groupID = new List<string> { group.Id.ToString() }, templateModel = new TemplateModel { Name = "T1" } };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(to.Id);
            hit.Source.Returns(to);
            var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
            resp.IsValid.Returns(true);
            resp.Documents.Returns(new List<TemplateOwner> { to });
            resp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });

            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.Get(osClient);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var docs = Assert.IsAssignableFrom<IEnumerable<TemplateOwner>>(ok.Value);
            Assert.Single(docs);
            Assert.Equal("t1", docs.First().Id);
        }

        // Deleted templates must already be removed by OpenSearch, otherwise the pages would be wrong.
        private static void AssertQueryExcludesDeleted(Func<SearchDescriptor<TemplateOwner>, ISearchRequest> selector)
        {
            var request = selector(new SearchDescriptor<TemplateOwner>());
            IQueryContainer query = request.Query;

            Assert.NotNull(query.Bool);
            Assert.NotNull(query.Bool.MustNot);
            var hasIsDeletedExclusion = query.Bool.MustNot
                .Cast<IQueryContainer>()
                .Any(qc => qc.Term != null
                    && string.Equals(qc.Term.Field.Name, "isDeleted", StringComparison.Ordinal)
                    && Equals(qc.Term.Value, true));

            Assert.True(hasIsDeletedExclusion, "Query is missing a must_not term(isDeleted: true) clause");
        }

        [Fact]
        public async Task Get_QueryExcludesSoftDeletedTemplates()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantReadTemplates: true);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var to = new TemplateOwner { Id = "t-active", userID = user.Id.ToString(), groupID = new List<string> { group.Id.ToString() }, templateModel = new TemplateModel { Name = "Active" } };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(to.Id);
            hit.Source.Returns(to);
            var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
            resp.IsValid.Returns(true);
            resp.Documents.Returns(new List<TemplateOwner> { to });
            resp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });

            Func<SearchDescriptor<TemplateOwner>, ISearchRequest> capturedQuery = null;
            osClient.SearchAsync(
                    Arg.Do<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(f => capturedQuery = f),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            await controller.Get(osClient);

            Assert.NotNull(capturedQuery);
            AssertQueryExcludesDeleted(capturedQuery);
        }

        [Fact]
        public async Task GetEditable_ReturnsTemplates_WhenUserHasWriteTemplates()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantWriteTemplates: true);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var to = new TemplateOwner { Id = "t-edit", userID = user.Id.ToString(), groupID = new List<string> { group.Id.ToString() }, templateModel = new TemplateModel { Name = "Edit" } };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(to.Id);
            hit.Source.Returns(to);
            var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
            resp.IsValid.Returns(true);
            resp.Documents.Returns(new List<TemplateOwner> { to });
            resp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });

            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.GetEditable(osClient);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var docs = Assert.IsAssignableFrom<IEnumerable<TemplateOwner>>(ok.Value);
            Assert.Single(docs);
            Assert.Equal("t-edit", docs.First().Id);
        }

        [Fact]
        public async Task GetEditable_QueryExcludesSoftDeletedTemplates()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantWriteTemplates: true);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var to = new TemplateOwner { Id = "t-edit-active", userID = user.Id.ToString(), groupID = new List<string> { group.Id.ToString() }, templateModel = new TemplateModel { Name = "Active" } };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(to.Id);
            hit.Source.Returns(to);
            var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
            resp.IsValid.Returns(true);
            resp.Documents.Returns(new List<TemplateOwner> { to });
            resp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });

            Func<SearchDescriptor<TemplateOwner>, ISearchRequest> capturedQuery = null;
            osClient.SearchAsync(
                    Arg.Do<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(f => capturedQuery = f),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            await controller.GetEditable(osClient);

            Assert.NotNull(capturedQuery);
            AssertQueryExcludesDeleted(capturedQuery);
        }

        [Fact]
        public async Task GetById_ReturnsOk_WhenOwner()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantReadTemplates: true);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var to = new TemplateOwner { Id = "t-owner", userID = user.Id.ToString(), groupID = new List<string> { group.Id.ToString() }, templateModel = new TemplateModel { Name = "Owner" } };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(to.Id);
            hit.Source.Returns(to);
            var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
            resp.IsValid.Returns(true);
            resp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            resp.Documents.Returns(new List<TemplateOwner> { to });

            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.Get(osClient, "t-owner");

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var docs = Assert.IsAssignableFrom<IEnumerable<TemplateOwner>>(ok.Value);
            Assert.Single(docs);
            Assert.Equal("t-owner", docs.First().Id);
        }

        [Fact]
        public async Task Post_ReturnsForbid_WhenNoWriteTemplates()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantReadTemplates: false, grantWriteTemplates: false);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var model = new TemplateModel { GroupIds = new List<string> { group.Id.ToString() }, Name = "p" };

            var action = await controller.Post(model, db);

            Assert.IsType<ForbidResult>(action);
        }

        [Fact]
        public async Task Get_WithVersion_ReturnsOk_WhenOwner()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantReadTemplates: false);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            // The owner always has access.
            var to = new TemplateOwner { Id = "t-v-owner", userID = user.Id.ToString(), groupID = new List<string> { group.Id.ToString() }, templateModel = new TemplateModel { Name = "V" }, version = 2 };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(to.Id);
            hit.Source.Returns(to);
            var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
            resp.IsValid.Returns(true);
            resp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            resp.Documents.Returns(new List<TemplateOwner> { to });

            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.Get(to.Id, 2, CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var docs = Assert.IsAssignableFrom<IEnumerable<TemplateOwner>>(ok.Value);
            Assert.Single(docs);
        }

        [Fact]
        public async Task Get_WithVersion_StillReturnsSoftDeletedTemplate()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantReadTemplates: false);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            // Deleted templates are still available with id and version, because existing protocols need them.
            var to = new TemplateOwner
            {
                Id = "t-v-deleted", userID = user.Id.ToString(),
                groupID = new List<string> { group.Id.ToString() },
                templateModel = new TemplateModel { Name = "V" },
                version = 2,
                isDeleted = true
            };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(to.Id);
            hit.Source.Returns(to);
            var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
            resp.IsValid.Returns(true);
            resp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            resp.Documents.Returns(new List<TemplateOwner> { to });

            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.Get(to.Id, 2, CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var docs = Assert.IsAssignableFrom<IEnumerable<TemplateOwner>>(ok.Value);
            Assert.Single(docs);
            Assert.True(docs.First().isDeleted);
        }

        [Fact]
        public async Task Get_WithVersion_ReturnsForbid_WhenNoAccess()
        {
            using var db = CreateInMemoryDb();
            // Neither the right nor the owner
            var (user, group) = SeedUserWithGroup(db, grantReadTemplates: false, grantWriteTemplates: false);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var to = new TemplateOwner { Id = "t-noaccess2", userID = "someoneelse", groupID = new List<string> { Guid.NewGuid().ToString() }, templateModel = new TemplateModel { Name = "NoAccess" }, version = 1 };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(to.Id);
            hit.Source.Returns(to);
            var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
            resp.IsValid.Returns(true);
            resp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            resp.Documents.Returns(new List<TemplateOwner> { to });

            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.Get(to.Id, 1, CancellationToken.None);

            Assert.IsType<ForbidResult>(action.Result);
        }

        [Fact]
        public async Task Put_ReturnsOk_WhenWriteTemplatesAndNotOwner()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantWriteTemplates: true, grantReadTemplates: false);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            // Another owner, but the user may write templates in this group.
            var found = new TemplateOwner { Id = "tup", userID = "other", groupID = new List<string> { group.Id.ToString() }, templateModel = new TemplateModel { Name = "Old", GroupIds = new List<string> { group.Id.ToString() } }, version = 0 };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns("tup");
            hit.Index.Returns("templates");
            hit.Source.Returns(found);
            var searchResp = Substitute.For<ISearchResponse<TemplateOwner>>();
            searchResp.IsValid.Returns(true);
            searchResp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            searchResp.Documents.Returns(new List<TemplateOwner> { found });
            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(searchResp));

            var updateResp = Substitute.For<UpdateResponse<TemplateOwner>>();
            updateResp.IsValid.Returns(true);
            osClient.UpdateAsync<TemplateOwner>(Arg.Any<DocumentPath<TemplateOwner>>(), Arg.Any<Func<UpdateDescriptor<TemplateOwner, TemplateOwner>, IUpdateRequest<TemplateOwner, TemplateOwner>>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(updateResp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var model = new TemplateModel { GroupIds = new List<string> { group.Id.ToString() }, Name = "New", Schema = new List<Schema>(), NameFieldOfProtocol = new List<string>() };

            var action = await controller.Put(model, "tup");

            Assert.IsType<OkResult>(action);
        }

        // Without a group, the owners could no longer find the template.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Put_ReturnsBadRequest_WhenGroupIdsEmptyOrNull(bool emptyList)
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantWriteTemplates: true, grantReadTemplates: false);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var found = new TemplateOwner { Id = "tup-empty", userID = "other", groupID = new List<string> { group.Id.ToString() }, templateModel = new TemplateModel { Name = "Old", GroupIds = new List<string> { group.Id.ToString() } }, version = 0 };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns("tup-empty");
            hit.Index.Returns("templates");
            hit.Source.Returns(found);
            var searchResp = Substitute.For<ISearchResponse<TemplateOwner>>();
            searchResp.IsValid.Returns(true);
            searchResp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            searchResp.Documents.Returns(new List<TemplateOwner> { found });
            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(searchResp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var model = new TemplateModel { GroupIds = emptyList ? new List<string>() : null, Name = "New", Schema = new List<Schema>(), NameFieldOfProtocol = new List<string>() };

            var action = await controller.Put(model, "tup-empty");

            Assert.IsType<BadRequestObjectResult>(action);
            await osClient.DidNotReceive().UpdateAsync<TemplateOwner>(Arg.Any<DocumentPath<TemplateOwner>>(), Arg.Any<Func<UpdateDescriptor<TemplateOwner, TemplateOwner>, IUpdateRequest<TemplateOwner, TemplateOwner>>>(), Arg.Any<CancellationToken>());
        }

        // A template of the own group can be added to subgroups. A template that only belongs to the subgroup can't
        // be changed.
        [Theory]
        [InlineData(false, typeof(NotFoundResult))]
        [InlineData(true, typeof(OkResult))]
        public async Task Put_WithEditHierarchy_OnlyEditsTemplatesOfOwnGroup(bool templateBelongsToParent, Type expectedResult)
        {
            using var db = CreateInMemoryDb();

            var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
            var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };
            var parentRole = new GroupRole
            {
                Id = Guid.NewGuid(),
                Name = "ParentRole",
                Group = parent,
                GroupId = parent.Id,
                Permissions = new List<GroupPermission>
                {
                    new(PermissionIdentifiers.WriteTemplates),
                    new(PermissionIdentifiers.EditHierarchy)
                }
            };
            parent.Roles.Add(parentRole);
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u-hier", Name = "User", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRole } };
            parentRole.RoleUserMembers.Add(user);

            db.Groups.AddRange(parent, child);
            db.GroupRoles.Add(parentRole);
            db.GroupParentChildLinks.Add(new GroupParentChildLink { ParentId = parent.Id, ChildId = child.Id });
            db.UserEntities.Add(user);
            db.SaveChanges();

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var storedGroupId = templateBelongsToParent ? parent.Id.ToString() : child.Id.ToString();
            var found = new TemplateOwner { Id = "t-hier", userID = "other", groupID = new List<string> { storedGroupId }, templateModel = new TemplateModel { Name = "Old", GroupIds = new List<string> { storedGroupId } }, version = 0 };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns("t-hier");
            hit.Index.Returns("templates");
            hit.Source.Returns(found);
            var searchResp = Substitute.For<ISearchResponse<TemplateOwner>>();
            searchResp.IsValid.Returns(true);
            searchResp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            searchResp.Documents.Returns(new List<TemplateOwner> { found });
            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(searchResp));

            var updateResp = Substitute.For<UpdateResponse<TemplateOwner>>();
            updateResp.IsValid.Returns(true);
            osClient.UpdateAsync<TemplateOwner>(Arg.Any<DocumentPath<TemplateOwner>>(), Arg.Any<Func<UpdateDescriptor<TemplateOwner, TemplateOwner>, IUpdateRequest<TemplateOwner, TemplateOwner>>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(updateResp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var newGroupIds = templateBelongsToParent
                ? new List<string> { parent.Id.ToString(), child.Id.ToString() }
                : new List<string> { child.Id.ToString() };
            var model = new TemplateModel { GroupIds = newGroupIds, Name = "New", Schema = new List<Schema>(), NameFieldOfProtocol = new List<string>() };

            var action = await controller.Put(model, "t-hier");

            Assert.IsType(expectedResult, action);
        }

        [Fact]
        public async Task Put_ReturnsForbid_WhenNoWriteTemplatesAndNotOwner()
        {
            using var db = CreateInMemoryDb();
            // Without WriteTemplates
            var (user, group) = SeedUserWithGroup(db, grantWriteTemplates: false, grantReadTemplates: false);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var emptyResp = Substitute.For<ISearchResponse<TemplateOwner>>();
            emptyResp.IsValid.Returns(true);
            emptyResp.Documents.Returns(new List<TemplateOwner>());
            emptyResp.Hits.Returns(new List<IHit<TemplateOwner>>());

            // Template of another user
            var found = new TemplateOwner { Id = "tput-no2", userID = "other", groupID = new List<string> { Guid.NewGuid().ToString() }, templateModel = new TemplateModel { Name = "Old", GroupIds = new List<string> { group.Id.ToString() } }, version = 0 };
            var hitById = Substitute.For<IHit<TemplateOwner>>();
            hitById.Id.Returns(found.Id);
            hitById.Index.Returns("templates");
            hitById.Source.Returns(found);
            var respById = Substitute.For<ISearchResponse<TemplateOwner>>();
            respById.IsValid.Returns(true);
            respById.Hits.Returns(new List<IHit<TemplateOwner>> { hitById });
            respById.Documents.Returns(new List<TemplateOwner> { found });

            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(emptyResp), Task.FromResult(respById));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var model = new TemplateModel { GroupIds = new List<string> { group.Id.ToString() }, Name = "NewName", Schema = new List<Schema>(), NameFieldOfProtocol = new List<string>() };

            var action = await controller.Put(model, "tput-no2");

            Assert.IsType<NotFoundResult>(action);
        }

        [Fact]
        public async Task Put_ReturnsNotFound_WhenOwnerWithoutWriteTemplates()
        {
            using var db = CreateInMemoryDb();
            // Without WriteTemplates
            var (user, group) = SeedUserWithGroup(db, grantWriteTemplates: false, grantReadTemplates: true);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var emptyResp = Substitute.For<ISearchResponse<TemplateOwner>>();
            emptyResp.IsValid.Returns(true);
            emptyResp.Documents.Returns(new List<TemplateOwner>());
            emptyResp.Hits.Returns(new List<IHit<TemplateOwner>>());

            // Template of this user
            var found = new TemplateOwner { Id = "towner2", userID = user.Id.ToString(), groupID = new List<string> { group.Id.ToString() }, templateModel = new TemplateModel { Name = "Old", GroupIds = new List<string> { group.Id.ToString() } }, version = 0 };
            var hitById = Substitute.For<IHit<TemplateOwner>>();
            hitById.Id.Returns("towner2");
            hitById.Index.Returns("templates");
            hitById.Source.Returns(found);
            var respById = Substitute.For<ISearchResponse<TemplateOwner>>();
            respById.IsValid.Returns(true);
            respById.Hits.Returns(new List<IHit<TemplateOwner>> { hitById });
            respById.Documents.Returns(new List<TemplateOwner> { found });

            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(emptyResp), Task.FromResult(respById));

            var updateResp = Substitute.For<UpdateResponse<TemplateOwner>>();
            updateResp.IsValid.Returns(true);
            osClient.UpdateAsync<TemplateOwner>(Arg.Any<DocumentPath<TemplateOwner>>(), Arg.Any<Func<UpdateDescriptor<TemplateOwner, TemplateOwner>, IUpdateRequest<TemplateOwner, TemplateOwner>>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(updateResp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var model = new TemplateModel { GroupIds = new List<string> { group.Id.ToString() }, Name = "NewName", Schema = new List<Schema>(), NameFieldOfProtocol = new List<string>() };

            var action = await controller.Put(model, "towner2");

            Assert.IsType<NotFoundResult>(action);
        }

        [Fact]
        public async Task GetById_ReturnsForbid_WhenNotAuthorized()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantReadTemplates: false);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var to = new TemplateOwner { Id = "t-noauth2", userID = "someoneelse", groupID = new List<string> { Guid.NewGuid().ToString() }, templateModel = new TemplateModel { Name = "NoAuth" } };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(to.Id);
            hit.Source.Returns(to);
            var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
            resp.IsValid.Returns(true);
            resp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            resp.Documents.Returns(new List<TemplateOwner> { to });

            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.Get(osClient, to.Id);

            Assert.IsType<ForbidResult>(action.Result);
        }

        [Fact]
        public async Task Delete_ReturnsOk_WhenAuthorized()
        {
            using var db = CreateInMemoryDb();
            var group = new Group { Id = Guid.NewGuid(), Name = "G" };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "R", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission> { new GroupPermission(PermissionIdentifiers.ManageTemplates), new GroupPermission(PermissionIdentifiers.WriteTemplates) } };
            group.Roles = new List<GroupRole> { role };
            var user = new UserEntity { Id = Guid.NewGuid(), Name = "USER", AuthProvider = "test", AuthProviderUserId = "u3", GroupRoles = new List<GroupRole> { role } };
            role.RoleUserMembers = new List<UserEntity> { user };
            db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var found = new TemplateOwner { Id = "tdel", userID = "other", groupID = new List<string> { group.Id.ToString() }, templateModel = new TemplateModel { Name = "D", GroupIds = new List<string> { group.Id.ToString() } } };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns("tdel");
            hit.Index.Returns("templates");
            hit.Source.Returns(found);
            var searchResp = Substitute.For<ISearchResponse<TemplateOwner>>();
            searchResp.IsValid.Returns(true);
            searchResp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            searchResp.Documents.Returns(new List<TemplateOwner> { found });
            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(searchResp));

            // The template is only marked as deleted.
            var updateResp = Substitute.For<UpdateResponse<TemplateOwner>>();
            updateResp.IsValid.Returns(true);
            osClient.UpdateAsync<TemplateOwner>(Arg.Any<DocumentPath<TemplateOwner>>(), Arg.Any<Func<UpdateDescriptor<TemplateOwner, TemplateOwner>, IUpdateRequest<TemplateOwner, TemplateOwner>>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(updateResp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.Delete("tdel");

            Assert.IsType<OkResult>(action);
            Assert.True(found.isDeleted);
        }

        [Fact]
        public async Task Delete_ReturnsForbid_WhenNotAuthorized()
        {
            using var db = CreateInMemoryDb();
            // Without ManageTemplates and WriteTemplates
            var group = new Group { Id = Guid.NewGuid(), Name = "G" };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "R", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            group.Roles = new List<GroupRole> { role };
            var user = new UserEntity { Id = Guid.NewGuid(), Name = "USER", AuthProvider = "test", AuthProviderUserId = "u4", GroupRoles = new List<GroupRole> { role } };
            role.RoleUserMembers = new List<UserEntity> { user };
            db.Groups.Add(group); db.GroupRoles.Add(role); db.UserEntities.Add(user); db.SaveChanges();

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var found = new TemplateOwner { Id = "tdel2", userID = "other", groupID = new List<string> { group.Id.ToString() }, templateModel = new TemplateModel { Name = "D", GroupIds = new List<string> { group.Id.ToString() } } };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns("tdel2");
            hit.Index.Returns("templates");
            hit.Source.Returns(found);
            var searchResp = Substitute.For<ISearchResponse<TemplateOwner>>();
            searchResp.IsValid.Returns(true);
            searchResp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            searchResp.Documents.Returns(new List<TemplateOwner> { found });
            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(searchResp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.Delete("tdel2");

            Assert.IsType<ForbidResult>(action);
        }

        [Fact]
        public async Task Get_WithVersion_ReturnsOk_WhenHasReadTemplates()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantReadTemplates: true);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            // Another owner, so ReadTemplates is needed.
            var to = new TemplateOwner { Id = "t-v", userID = Guid.NewGuid().ToString(), groupID = new List<string> { group.Id.ToString() }, templateModel = new TemplateModel { Name = "V" }, version = 2 };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(to.Id);
            hit.Source.Returns(to);
            var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
            resp.IsValid.Returns(true);
            resp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            resp.Documents.Returns(new List<TemplateOwner> { to });

            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.Get(to.Id, 2, CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var docs = Assert.IsAssignableFrom<IEnumerable<TemplateOwner>>(ok.Value);
            Assert.Single(docs);
        }

        private static Element WarningTestField(string id, string type = "Text") => new()
        {
            ID = id,
            Name = id,
            Type = type,
            Options = type == "YesNo" ? new List<string> { "{\"Name\":\"Ja\",\"Type\":\"true\"}", "{\"Name\":\"Nein\",\"Type\":\"false\"}" } : null,
        };

        private static Ruleset WarningTestRule(string trigger, string value, string action, string target) => new()
        {
            ID = $"rule-{trigger}-{value}-{action}-{target}",
            TriggerFieldId = trigger,
            Condition = new RuleCondition { Operator = "equals", Value = value },
            Actions = new List<RuleAction> { new() { Type = action, TargetFieldIds = new List<string> { target } } },
        };

        // "a" gets the warning mixedShowHide, "b" gets yesNoUnansweredChanged.
        private static TemplateModel LegacyTemplateModel(Group group, bool predefined) => new()
        {
            Name = "Legacy",
            GroupIds = new List<string> { group.Id.ToString() },
            NameFieldOfProtocol = new List<string>(),
            Actions = new List<HVO.Domain.Action>(),
            IsPredefined = predefined,
            Predefined = predefined ? new PredefinedTemplateReference { Id = "library", Version = 1 } : null,
            Schema = new List<Schema>
            {
                new()
                {
                    Name = "K",
                    Elements = new List<Element> { WarningTestField("cb", "Checkbox"), WarningTestField("yn", "YesNo"), WarningTestField("a"), WarningTestField("b") },
                    Ruleset = new List<Ruleset>
                    {
                        WarningTestRule("cb", "true", "showField", "a"),
                        WarningTestRule("yn", "true", "hideField", "a"),
                        WarningTestRule("yn", "false", "showField", "b"),
                    },
                },
            },
        };

        // Copy of the template as the app receives it, converted and with warnings
        private static TemplateModel AsLoadedByTheApp(TemplateModel stored)
        {
            var copy = System.Text.Json.JsonSerializer.Deserialize<TemplateModel>(System.Text.Json.JsonSerializer.Serialize(stored))!;
            HVO.Domain.Conditions.LegacyRulesetConverter.Normalize(copy);
            return copy;
        }

        // Sends the template with PUT and returns the result and the saved document.
        private static async Task<(IActionResult Result, TemplateOwner? Indexed)> PutWarningTest(
            ApplicationDbContext db, UserEntity user, Group group, TemplateModel stored, TemplateModel request)
        {
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var found = new TemplateOwner
            {
                Id = "tw", userID = "other", groupID = new List<string> { group.Id.ToString() }, templateModel = stored,
                isPredefined = stored.IsPredefined, predefined = stored.Predefined,
            };
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(found.Id);
            hit.Source.Returns(found);
            var searchResp = Substitute.For<ISearchResponse<TemplateOwner>>();
            searchResp.IsValid.Returns(true);
            searchResp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            searchResp.Documents.Returns(new List<TemplateOwner> { found });
            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(searchResp));

            TemplateOwner? indexed = null;
            var updateResp = Substitute.For<UpdateResponse<TemplateOwner>>();
            updateResp.IsValid.Returns(true);
            osClient.UpdateAsync<TemplateOwner>(Arg.Any<DocumentPath<TemplateOwner>>(),
                    Arg.Do<Func<UpdateDescriptor<TemplateOwner, TemplateOwner>, IUpdateRequest<TemplateOwner, TemplateOwner>>>(
                        selector => indexed = selector(new UpdateDescriptor<TemplateOwner, TemplateOwner>("tw")).Doc),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(updateResp));

            var controller = new TemplateController(Substitute.For<ILogger<TemplateController>>(), minio, osClient, db, Substitute.For<IMediator>())
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            return (await controller.Put(request, found.Id), indexed);
        }

        private static IEnumerable<(string, string)> WarningPairs(TemplateModel? model) =>
            (model?.ConversionWarnings ?? new List<HVO.Domain.Conditions.ConversionWarning>()).Select(w => (w.TargetId, w.Code));

        [Fact]
        public async Task Put_StoresOnlyOpenWarningsOfTheStoredVersion_AndNoLegacyRules()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantWriteTemplates: true);
            var stored = LegacyTemplateModel(group, predefined: false);
            var request = AsLoadedByTheApp(stored);
            request.ConversionWarnings = new List<HVO.Domain.Conditions.ConversionWarning>
            {
                new() { TargetId = "A", Code = HVO.Domain.Conditions.ConversionWarning.MixedShowHide },
                new() { TargetId = "cb", Code = HVO.Domain.Conditions.ConversionWarning.CycleRemoved }, // Never existed
            };

            var (result, indexed) = await PutWarningTest(db, user, group, stored, request);

            Assert.IsType<OkResult>(result);
            Assert.Equal(new[] { ("a", HVO.Domain.Conditions.ConversionWarning.MixedShowHide) }, WarningPairs(indexed!.templateModel));
            Assert.All(indexed.templateModel.Schema, s => Assert.Null(s.Ruleset));
        }

        [Fact]
        public async Task Put_WithoutWarnings_KeepsTheStoredOnes()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantWriteTemplates: true);
            // Already saved once, so only the warnings are left.
            var stored = AsLoadedByTheApp(LegacyTemplateModel(group, predefined: false));
            var request = AsLoadedByTheApp(stored);
            request.ConversionWarnings = null;

            var (result, indexed) = await PutWarningTest(db, user, group, stored, request);

            Assert.IsType<OkResult>(result);
            Assert.Equal(WarningPairs(stored), WarningPairs(indexed!.templateModel));
            Assert.Equal(2, indexed.templateModel.ConversionWarnings!.Count);
        }

        [Fact]
        public async Task Put_LockedLibraryTemplateWithLegacyRules_MarkingWarningsAsDone_IsAllowed()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantWriteTemplates: true);
            var stored = LegacyTemplateModel(group, predefined: true);
            var request = AsLoadedByTheApp(stored);
            request.ConversionWarnings = new List<HVO.Domain.Conditions.ConversionWarning>();

            var (result, indexed) = await PutWarningTest(db, user, group, stored, request);

            Assert.IsType<OkResult>(result);
            // Empty instead of null, because OpenSearch would then keep the old warnings.
            Assert.Empty(indexed!.templateModel.ConversionWarnings!);
        }

        [Fact]
        public async Task Put_LockedLibraryTemplateWithLegacyRules_OtherChanges_AreStillRejected()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantWriteTemplates: true);
            var stored = LegacyTemplateModel(group, predefined: true);
            var request = AsLoadedByTheApp(stored);
            request.Schema[0].Elements.Single(e => e.ID == "a").Name = "changed";

            var (result, indexed) = await PutWarningTest(db, user, group, stored, request);

            Assert.IsType<BadRequestObjectResult>(result);
            Assert.Null(indexed);
        }
    }

}
