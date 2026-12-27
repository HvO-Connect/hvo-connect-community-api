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
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using OpenSearch.Client;
using Xunit;

namespace API.Tests.Template
{
    public class UnitTestHierarchyEndpoints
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

        private static (UserEntity user, Group parent, Group child, GroupParentChildLink link) SeedParentChildAndUser(ApplicationDbContext db, bool parentHasEditHierarchy)
        {
            var parent = new Group
            {
                Id = Guid.NewGuid(),
                Name = "Parent",
                Roles = new List<GroupRole>()
            };

            var parentRole = new GroupRole
            {
                Id = Guid.NewGuid(),
                Name = "ParentRole",
                Group = parent,
                GroupId = parent.Id,
                Permissions = new List<GroupPermission>()
            };

            if (parentHasEditHierarchy)
            {
                parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
            }

            parent.Roles.Add(parentRole);

            var child = new Group
            {
                Id = Guid.NewGuid(),
                Name = "Child",
                Roles = new List<GroupRole>()
            };

            var childRole = new GroupRole
            {
                Id = Guid.NewGuid(),
                Name = "ChildRole",
                Group = child,
                GroupId = child.Id,
                Permissions = new List<GroupPermission>()
            };

            child.Roles.Add(childRole);

            var link = new GroupParentChildLink
            {
                ParentId = parent.Id,
                Parent = parent,
                ChildId = child.Id,
                Child = child,
                AllowedTemplateIdsToEvaluate = new List<string>(),
                AllowedTemplateIdsToView = new List<string>()
            };

            parent.Children = new List<GroupParentChildLink> { link };
            child.Parents = new List<GroupParentChildLink> { link };

            var user = new UserEntity
            {
                Id = Guid.NewGuid(),
                AuthProvider = "test",
                AuthProviderUserId = "u1",
                Name = "User One",
                FirstName = "User",
                LastName = "One",
                OwnedGroups = new List<Group>(),
                AppRoles = Array.Empty<ApplicationRole>(),
                GroupRoles = new List<GroupRole> { parentRole }
            };
            parentRole.RoleUserMembers.Add(user);

            db.Groups.Add(parent);
            db.Groups.Add(child);
            db.GroupRoles.Add(parentRole);
            db.GroupRoles.Add(childRole);
            db.GroupParentChildLinks.Add(link);
            db.UserEntities.Add(user);

            db.SaveChanges();

            return (user, parent, child, link);
        }

        private static (UserEntity user, Group root, Group mid, Group leaf, GroupParentChildLink rootMidLink, GroupParentChildLink midLeafLink)
            SeedThreeLevelHierarchyAndUser(ApplicationDbContext db)
        {
            var root = new Group { Id = Guid.NewGuid(), Name = "Root", Roles = new List<GroupRole>() };
            var rootRole = new GroupRole
            {
                Id = Guid.NewGuid(),
                Name = "RootRole",
                Group = root,
                GroupId = root.Id,
                Permissions = new List<GroupPermission> { new GroupPermission(PermissionIdentifiers.EditHierarchy) }
            };
            root.Roles.Add(rootRole);

            var mid = new Group { Id = Guid.NewGuid(), Name = "Mid", Roles = new List<GroupRole>() };
            var midRole = new GroupRole { Id = Guid.NewGuid(), Name = "MidRole", Group = mid, GroupId = mid.Id, Permissions = new List<GroupPermission>() };
            mid.Roles.Add(midRole);

            var leaf = new Group { Id = Guid.NewGuid(), Name = "Leaf", Roles = new List<GroupRole>() };
            var leafRole = new GroupRole { Id = Guid.NewGuid(), Name = "LeafRole", Group = leaf, GroupId = leaf.Id, Permissions = new List<GroupPermission>() };
            leaf.Roles.Add(leafRole);

            var rootMidLink = new GroupParentChildLink
            {
                ParentId = root.Id,
                Parent = root,
                ChildId = mid.Id,
                Child = mid,
                AllowedTemplateIdsToEvaluate = new List<string>(),
                AllowedTemplateIdsToView = new List<string>()
            };
            var midLeafLink = new GroupParentChildLink
            {
                ParentId = mid.Id,
                Parent = mid,
                ChildId = leaf.Id,
                Child = leaf,
                AllowedTemplateIdsToEvaluate = new List<string>(),
                AllowedTemplateIdsToView = new List<string>()
            };

            root.Children = new List<GroupParentChildLink> { rootMidLink };
            mid.Parents = new List<GroupParentChildLink> { rootMidLink };
            mid.Children = new List<GroupParentChildLink> { midLeafLink };
            leaf.Parents = new List<GroupParentChildLink> { midLeafLink };

            var user = new UserEntity
            {
                Id = Guid.NewGuid(),
                AuthProvider = "test",
                AuthProviderUserId = "u-branch",
                Name = "Branch User",
                FirstName = "Branch",
                LastName = "User",
                OwnedGroups = new List<Group>(),
                AppRoles = Array.Empty<ApplicationRole>(),
                GroupRoles = new List<GroupRole> { rootRole }
            };
            rootRole.RoleUserMembers.Add(user);

            db.Groups.AddRange(root, mid, leaf);
            db.GroupRoles.AddRange(rootRole, midRole, leafRole);
            db.GroupParentChildLinks.AddRange(rootMidLink, midLeafLink);
            db.UserEntities.Add(user);
            db.SaveChanges();

            return (user, root, mid, leaf, rootMidLink, midLeafLink);
        }

        private static (ILogger<TemplateController> logger, IOpenSearchClient osClient, Minio.IMinioClient minio, IMediator mediator) CreateTemplateControllerDeps()
        {
            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));
            return (logger, osClient, minio, mediator);
        }

        // Deleted templates must already be removed by OpenSearch, otherwise the pages would be wrong.
        private static void AssertQueryExcludesDeleted(Func<SearchDescriptor<HVO.Domain.TemplateOwner>, ISearchRequest> selector)
        {
            var request = selector(new SearchDescriptor<HVO.Domain.TemplateOwner>());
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
        public async Task GetTemplatesForCurrentAndRootParentGroup_QueryExcludesSoftDeletedTemplates()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: true);
            link.AllowedTemplateIdsToView!.Add("templ-1");
            db.SaveChanges();

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var templateOwner = new HVO.Domain.TemplateOwner
            {
                Id = "templ-1",
                userID = user.Id.ToString(),
                groupID = new List<string> { parent.Id.ToString() },
                templateModel = new TemplateModel { Name = "T1" },
                version = 0
            };
            var hit = Substitute.For<IHit<HVO.Domain.TemplateOwner>>();
            hit.Id.Returns(templateOwner.Id);
            hit.Source.Returns(templateOwner);
            var searchResponse = Substitute.For<ISearchResponse<HVO.Domain.TemplateOwner>>();
            searchResponse.IsValid.Returns(true);
            searchResponse.Documents.Returns(new List<HVO.Domain.TemplateOwner> { templateOwner });
            searchResponse.Hits.Returns(new List<IHit<HVO.Domain.TemplateOwner>> { hit });

            Func<SearchDescriptor<HVO.Domain.TemplateOwner>, ISearchRequest> capturedQuery = null;
            osClient.SearchAsync(
                    Arg.Do<Func<SearchDescriptor<HVO.Domain.TemplateOwner>, ISearchRequest>>(f => capturedQuery = f),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(searchResponse));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            await controller.getTempatesForCurrentAndRootParentGroup(osClient, child.Id);

            Assert.NotNull(capturedQuery);
            AssertQueryExcludesDeleted(capturedQuery);
        }

        [Fact]
        public async Task GetAllowedForChild_QueryExcludesSoftDeletedTemplates()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: true);
            link.AllowedTemplateIdsToEvaluate!.Add("templ-eval");
            link.AllowedTemplateIdsToView!.Add("templ-view");
            db.SaveChanges();

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var to1 = new HVO.Domain.TemplateOwner { Id = "templ-view", templateModel = new TemplateModel { Name = "ViewT" } };
            var to2 = new HVO.Domain.TemplateOwner { Id = "templ-eval", templateModel = new TemplateModel { Name = "EvalT" } };
            var hit1 = Substitute.For<IHit<HVO.Domain.TemplateOwner>>();
            hit1.Id.Returns(to1.Id);
            hit1.Source.Returns(to1);
            var hit2 = Substitute.For<IHit<HVO.Domain.TemplateOwner>>();
            hit2.Id.Returns(to2.Id);
            hit2.Source.Returns(to2);
            var searchResponse = Substitute.For<ISearchResponse<HVO.Domain.TemplateOwner>>();
            searchResponse.IsValid.Returns(true);
            searchResponse.Documents.Returns(new List<HVO.Domain.TemplateOwner> { to1, to2 });
            searchResponse.Hits.Returns(new List<IHit<HVO.Domain.TemplateOwner>> { hit1, hit2 });

            Func<SearchDescriptor<HVO.Domain.TemplateOwner>, ISearchRequest> capturedQuery = null;
            osClient.SearchAsync(
                    Arg.Do<Func<SearchDescriptor<HVO.Domain.TemplateOwner>, ISearchRequest>>(f => capturedQuery = f),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(searchResponse));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            await controller.GetAllowedForChild(parent.Id, child.Id, osClient, CancellationToken.None);

            Assert.NotNull(capturedQuery);
            AssertQueryExcludesDeleted(capturedQuery);
        }

        [Fact]
        public async Task GetTemplatesForCurrentAndRootParentGroup_ReturnsTemplates_WhenParentHasEditHierarchy()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: true);
            link.AllowedTemplateIdsToView!.Add("templ-1");
            db.SaveChanges();

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
                var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var templateOwner = new HVO.Domain.TemplateOwner
            {
                Id = "templ-1",
                userID = user.Id.ToString(),
                groupID = new List<string> { parent.Id.ToString() },
                templateModel = new TemplateModel { Name = "T1" },
                version = 0
            };

            var hit = Substitute.For<IHit<HVO.Domain.TemplateOwner>>();
            hit.Id.Returns(templateOwner.Id);
            hit.Source.Returns(templateOwner);

            var searchResponse = Substitute.For<ISearchResponse<HVO.Domain.TemplateOwner>>();
            searchResponse.IsValid.Returns(true);
            searchResponse.Documents.Returns(new List<HVO.Domain.TemplateOwner> { templateOwner });
            searchResponse.Hits.Returns(new List<IHit<HVO.Domain.TemplateOwner>> { hit });

            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<HVO.Domain.TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(searchResponse));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.getTempatesForCurrentAndRootParentGroup(osClient, child.Id);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var dto = Assert.IsType<API.Data.Mappers.TemplatesForGroupDto>(ok.Value);
            Assert.Single(dto.View);
            Assert.Equal("templ-1", dto.View[0].Id);
        }

        [Fact]
        public async Task GetAllowedForChild_ReturnsAllowedLists_WhenAuthorized()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: true);
            link.AllowedTemplateIdsToEvaluate!.Add("templ-eval");
            link.AllowedTemplateIdsToView!.Add("templ-view");
            db.SaveChanges();

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
                var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var to1 = new HVO.Domain.TemplateOwner { Id = "templ-view", templateModel = new TemplateModel { Name = "ViewT" } };
            var to2 = new HVO.Domain.TemplateOwner { Id = "templ-eval", templateModel = new TemplateModel { Name = "EvalT" } };

            var hit1 = Substitute.For<IHit<HVO.Domain.TemplateOwner>>();
            hit1.Id.Returns(to1.Id);
            hit1.Source.Returns(to1);
            var hit2 = Substitute.For<IHit<HVO.Domain.TemplateOwner>>();
            hit2.Id.Returns(to2.Id);
            hit2.Source.Returns(to2);

            var searchResponse = Substitute.For<ISearchResponse<HVO.Domain.TemplateOwner>>();
            searchResponse.IsValid.Returns(true);
            searchResponse.Documents.Returns(new List<HVO.Domain.TemplateOwner> { to1, to2 });
            searchResponse.Hits.Returns(new List<IHit<HVO.Domain.TemplateOwner>> { hit1, hit2 });

            osClient.SearchAsync(Arg.Any<Func<SearchDescriptor<HVO.Domain.TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(searchResponse));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.GetAllowedForChild(parent.Id, child.Id, osClient, CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var dto = Assert.IsType<API.Data.Mappers.TemplatesForGroupDto>(ok.Value);
            Assert.Single(dto.Evaluate);
            Assert.Single(dto.View);
            Assert.Equal("templ-eval", dto.Evaluate[0].Id);
            Assert.Equal("templ-view", dto.View[0].Id);
        }

        [Fact]
        public async Task PutAllowedTemplatesForChildGroup_AddsTemplate_WhenAuthorized()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: true);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
                var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var body = new TemplateController.ModifyAllowedListDTO("new-templ", "view", "add");

            var action = await controller.PutAllowedTempatesForChildGroup(osClient, child.Id, parent.Id, body, CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var returned = Assert.IsType<API.Data.Mappers.GroupMapperDTOs.ChildLinkDTO>(ok.Value);
            Assert.NotNull(returned.AllowedTemplateIdsToView);
            Assert.Contains("new-templ", returned.AllowedTemplateIdsToView);

            var persisted = db.GroupParentChildLinks.Single(l => l.ParentId == parent.Id && l.ChildId == child.Id);
            Assert.NotNull(persisted.AllowedTemplateIdsToView);
            Assert.Contains("new-templ", persisted.AllowedTemplateIdsToView!);
        }

        [Fact]
        public async Task GetTemplatesForCurrentAndRootParentGroup_ReturnsForbid_WhenParentLacksEditHierarchy()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: false);
            link.AllowedTemplateIdsToView.Add("templ-1");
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

            var action = await controller.getTempatesForCurrentAndRootParentGroup(osClient, child.Id);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var dto = Assert.IsType<API.Data.Mappers.TemplatesForGroupDto>(ok.Value);
            Assert.Empty(dto.View);
            Assert.Empty(dto.Evaluate);
        }

        [Fact]
        public async Task GetAllowedForChild_ReturnsForbid_WhenParentLacksEditHierarchy()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: false);
            link.AllowedTemplateIdsToEvaluate.Add("templ-eval");
            link.AllowedTemplateIdsToView.Add("templ-view");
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

            var action = await controller.GetAllowedForChild(parent.Id, child.Id, osClient, CancellationToken.None);

            Assert.IsType<ForbidResult>(action.Result);
        }

        [Fact]
        public async Task PutAllowedTemplatesForChildGroup_ReturnsForbid_WhenParentLacksEditHierarchy()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: false);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var body = new TemplateController.ModifyAllowedListDTO("new-templ", "view", "add");

            var action = await controller.PutAllowedTempatesForChildGroup(osClient, child.Id, parent.Id, body, CancellationToken.None);

            Assert.IsType<ForbidResult>(action.Result);

            var persisted = db.GroupParentChildLinks.Single(l => l.ParentId == parent.Id && l.ChildId == child.Id);
            Assert.DoesNotContain("new-templ", persisted.AllowedTemplateIdsToView ?? new List<string>());
        }

        // Older apps don't send a scope. Then "add" only changes this link, and "remove" also changes all links
        // below.
        // The response is a single object. This must stay the same.

        [Fact]
        public async Task PutAllowedTemplatesForChildGroup_Remove_WithoutScope_CascadesToDescendants_LikeBefore()
        {
            using var db = CreateInMemoryDb();
            var (user, root, mid, leaf, rootMidLink, midLeafLink) = SeedThreeLevelHierarchyAndUser(db);
            rootMidLink.AllowedTemplateIdsToView!.Add("templ-x");
            midLeafLink.AllowedTemplateIdsToView!.Add("templ-x");
            db.SaveChanges();

            var (logger, osClient, minio, mediator) = CreateTemplateControllerDeps();
            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var body = new TemplateController.ModifyAllowedListDTO("templ-x", "view", "remove");
            var action = await controller.PutAllowedTempatesForChildGroup(osClient, mid.Id, root.Id, body, CancellationToken.None);

            // A single object, not a list
            var ok = Assert.IsType<OkObjectResult>(action.Result);
            Assert.IsType<API.Data.Mappers.GroupMapperDTOs.ChildLinkDTO>(ok.Value);

            var persistedRootMid = db.GroupParentChildLinks.Single(l => l.ParentId == root.Id && l.ChildId == mid.Id);
            var persistedMidLeaf = db.GroupParentChildLinks.Single(l => l.ParentId == mid.Id && l.ChildId == leaf.Id);
            Assert.DoesNotContain("templ-x", persistedRootMid.AllowedTemplateIdsToView!);
            Assert.DoesNotContain("templ-x", persistedMidLeaf.AllowedTemplateIdsToView!);
        }

        [Fact]
        public async Task PutAllowedTemplatesForChildGroup_Remove_WithScopeSingle_DoesNotCascade()
        {
            using var db = CreateInMemoryDb();
            var (user, root, mid, leaf, rootMidLink, midLeafLink) = SeedThreeLevelHierarchyAndUser(db);
            rootMidLink.AllowedTemplateIdsToView!.Add("templ-x");
            midLeafLink.AllowedTemplateIdsToView!.Add("templ-x");
            db.SaveChanges();

            var (logger, osClient, minio, mediator) = CreateTemplateControllerDeps();
            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var body = new TemplateController.ModifyAllowedListDTO("templ-x", "view", "remove", scope: "single");
            var action = await controller.PutAllowedTempatesForChildGroup(osClient, mid.Id, root.Id, body, CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            Assert.IsType<API.Data.Mappers.GroupMapperDTOs.ChildLinkDTO>(ok.Value);

            var persistedRootMid = db.GroupParentChildLinks.Single(l => l.ParentId == root.Id && l.ChildId == mid.Id);
            var persistedMidLeaf = db.GroupParentChildLinks.Single(l => l.ParentId == mid.Id && l.ChildId == leaf.Id);
            Assert.DoesNotContain("templ-x", persistedRootMid.AllowedTemplateIdsToView!);
            // The link below is unchanged.
            Assert.Contains("templ-x", persistedMidLeaf.AllowedTemplateIdsToView!);
        }

        [Fact]
        public async Task PutAllowedTemplatesForChildGroup_Add_WithoutScope_OnlyTouchesSingleEdge_LikeBefore()
        {
            using var db = CreateInMemoryDb();
            var (user, root, mid, leaf, rootMidLink, midLeafLink) = SeedThreeLevelHierarchyAndUser(db);

            var (logger, osClient, minio, mediator) = CreateTemplateControllerDeps();
            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var body = new TemplateController.ModifyAllowedListDTO("templ-z", "view", "add");
            var action = await controller.PutAllowedTempatesForChildGroup(osClient, mid.Id, root.Id, body, CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            Assert.IsType<API.Data.Mappers.GroupMapperDTOs.ChildLinkDTO>(ok.Value);

            var persistedRootMid = db.GroupParentChildLinks.Single(l => l.ParentId == root.Id && l.ChildId == mid.Id);
            var persistedMidLeaf = db.GroupParentChildLinks.Single(l => l.ParentId == mid.Id && l.ChildId == leaf.Id);
            Assert.Contains("templ-z", persistedRootMid.AllowedTemplateIdsToView!);
            Assert.DoesNotContain("templ-z", persistedMidLeaf.AllowedTemplateIdsToView!);
        }

        [Fact]
        public async Task PutAllowedTemplatesForChildGroup_Add_WithScopeBranch_CascadesToDescendants()
        {
            using var db = CreateInMemoryDb();
            var (user, root, mid, leaf, rootMidLink, midLeafLink) = SeedThreeLevelHierarchyAndUser(db);

            var (logger, osClient, minio, mediator) = CreateTemplateControllerDeps();
            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var body = new TemplateController.ModifyAllowedListDTO("templ-y", "view", "add", scope: "branch");
            var action = await controller.PutAllowedTempatesForChildGroup(osClient, mid.Id, root.Id, body, CancellationToken.None);

            // With "branch", the response is a list of all changed links.
            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var returned = Assert.IsType<List<API.Data.Mappers.GroupMapperDTOs.ChildLinkDTO>>(ok.Value);
            Assert.Equal(2, returned.Count);
            Assert.Contains(returned, dto => dto.ChildId == mid.Id && dto.AllowedTemplateIdsToView.Contains("templ-y"));
            Assert.Contains(returned, dto => dto.ChildId == leaf.Id && dto.AllowedTemplateIdsToView.Contains("templ-y"));

            var persistedRootMid = db.GroupParentChildLinks.Single(l => l.ParentId == root.Id && l.ChildId == mid.Id);
            var persistedMidLeaf = db.GroupParentChildLinks.Single(l => l.ParentId == mid.Id && l.ChildId == leaf.Id);
            Assert.Contains("templ-y", persistedRootMid.AllowedTemplateIdsToView!);
            Assert.Contains("templ-y", persistedMidLeaf.AllowedTemplateIdsToView!);
        }

        [Fact]
        public async Task PutAllowedTemplatesForChildGroup_Remove_WithExplicitScopeBranch_ReturnsListButSameDbEffectAsDefault()
        {
            using var db = CreateInMemoryDb();
            var (user, root, mid, leaf, rootMidLink, midLeafLink) = SeedThreeLevelHierarchyAndUser(db);
            rootMidLink.AllowedTemplateIdsToView!.Add("templ-x");
            midLeafLink.AllowedTemplateIdsToView!.Add("templ-x");
            db.SaveChanges();

            var (logger, osClient, minio, mediator) = CreateTemplateControllerDeps();
            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var body = new TemplateController.ModifyAllowedListDTO("templ-x", "view", "remove", scope: "branch");
            var action = await controller.PutAllowedTempatesForChildGroup(osClient, mid.Id, root.Id, body, CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var returned = Assert.IsType<List<API.Data.Mappers.GroupMapperDTOs.ChildLinkDTO>>(ok.Value);
            Assert.Equal(2, returned.Count);

            var persistedRootMid = db.GroupParentChildLinks.Single(l => l.ParentId == root.Id && l.ChildId == mid.Id);
            var persistedMidLeaf = db.GroupParentChildLinks.Single(l => l.ParentId == mid.Id && l.ChildId == leaf.Id);
            Assert.DoesNotContain("templ-x", persistedRootMid.AllowedTemplateIdsToView!);
            Assert.DoesNotContain("templ-x", persistedMidLeaf.AllowedTemplateIdsToView!);
        }

        [Theory]
        [InlineData("add")]
        [InlineData("remove")]
        public async Task PutAllowedTemplatesForChildGroup_InvalidScope_ReturnsBadRequest_AndDoesNotModifyDb(string action)
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasEditHierarchy: true);
            link.AllowedTemplateIdsToView!.Add("templ-existing");
            db.SaveChanges();

            var (logger, osClient, minio, mediator) = CreateTemplateControllerDeps();
            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var body = new TemplateController.ModifyAllowedListDTO("templ-existing", "view", action, scope: "bogus");
            var result = await controller.PutAllowedTempatesForChildGroup(osClient, child.Id, parent.Id, body, CancellationToken.None);

            Assert.IsType<BadRequestResult>(result.Result);

            var persisted = db.GroupParentChildLinks.Single(l => l.ParentId == parent.Id && l.ChildId == child.Id);
            Assert.Contains("templ-existing", persisted.AllowedTemplateIdsToView!);
        }
    }
}
