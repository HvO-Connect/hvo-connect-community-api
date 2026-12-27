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
using static API.Controllers.TemplateController;

namespace API.Tests.StatisticTests
{
    public class GetAllTemplatesForSTatisticsTest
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

        private static (UserEntity user, Group parent, Group child, GroupParentChildLink link) SeedParentChildAndUser(ApplicationDbContext db, bool parentHasReadStatistics, bool parentHasReadChildGroupStatistics)
        {
            var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
            var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentRole", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
            if (parentHasReadStatistics)
                parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadStatistics));
            if (parentHasReadChildGroupStatistics)
                parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadChildGroupStatistics));
            parent.Roles.Add(parentRole);

            var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };
            var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildRole", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
            child.Roles.Add(childRole);

            var link = new GroupParentChildLink
            {
                ParentId = parent.Id,
                Parent = parent,
                ChildId = child.Id,
                Child = child,
                AllowedTemplateIdsToView = new List<string>(),
                AllowedTemplateIdsToEvaluate = new List<string>()
            };

            parent.Children = new List<GroupParentChildLink> { link };
            child.Parents = new List<GroupParentChildLink> { link };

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

        private static ISearchResponse<TemplateOwner> CreateTemplateSearchResp(TemplateOwner to)
        {
            var hit = Substitute.For<IHit<TemplateOwner>>();
            hit.Id.Returns(to.Id ?? "t");
            hit.Source.Returns(to);
            var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
            resp.IsValid.Returns(true);
            resp.Documents.Returns(new List<TemplateOwner> { to });
            resp.Hits.Returns(new List<IHit<TemplateOwner>> { hit });
            return resp;
        }

        private static void SetupOsClientForTemplateSearch(IOpenSearchClient osClient, IEnumerable<string> authorizedGroupIds, params TemplateOwner[] templates)
        {
            osClient.SearchAsync<TemplateOwner>(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(callInfo =>
                {
                    var selector = callInfo.Arg<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>();
                    var req = selector(new SearchDescriptor<TemplateOwner>());
                    var q = req?.Query?.ToString() ?? string.Empty;

                    var hits = new List<IHit<TemplateOwner>>();
                    var docs = new List<TemplateOwner>();

                    foreach (var t in templates)
                    {
                        var gid = t.groupID?.FirstOrDefault() ?? string.Empty;
                        if (!string.IsNullOrEmpty(gid) && authorizedGroupIds.Any(a => string.Equals(a, gid, StringComparison.OrdinalIgnoreCase)))
                        {
                            var hit = Substitute.For<IHit<TemplateOwner>>();
                            hit.Id.Returns(t.Id);
                            hit.Source.Returns(t);
                            hits.Add(hit);
                            docs.Add(t);
                            continue;
                        }

                        if (q.Contains("match_all", StringComparison.OrdinalIgnoreCase))
                        {
                            var hit = Substitute.For<IHit<TemplateOwner>>();
                            hit.Id.Returns(t.Id);
                            hit.Source.Returns(t);
                            hits.Add(hit);
                            docs.Add(t);
                            continue;
                        }
                    }

                    var resp = Substitute.For<ISearchResponse<TemplateOwner>>();
                    resp.IsValid.Returns(true);
                    resp.Documents.Returns(docs);
                    resp.Hits.Returns(hits);
                    return Task.FromResult(resp);
                });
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
        public async Task GroupScoped_QueryExcludesSoftDeletedTemplates()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasReadStatistics: true, parentHasReadChildGroupStatistics: true);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var tmpl = new TemplateOwner { Id = "templ-child", userID = user.Id.ToString(), groupID = new List<string> { child.Id.ToString() }, templateModel = new TemplateModel { Name = "T" }, version = 1 };
            var resp = CreateTemplateSearchResp(tmpl);

            Func<SearchDescriptor<TemplateOwner>, ISearchRequest> capturedQuery = null;
            osClient.SearchAsync(
                    Arg.Do<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(f => capturedQuery = f),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            await controller.GetAllTemplatesForStatistics(osClient);

            Assert.NotNull(capturedQuery);
            AssertQueryExcludesDeleted(capturedQuery);
        }

        [Fact]
        public async Task AdminMatchAll_QueryExcludesSoftDeletedTemplates()
        {
            using var db = CreateInMemoryDb();
            var user = new UserEntity
            {
                Id = Guid.NewGuid(),
                AuthProvider = "test",
                AuthProviderUserId = "u-admin",
                Name = "Admin",
                OwnedGroups = new List<Group>(),
                GroupRoles = new List<GroupRole>(),
                AppRoles = new List<ApplicationRole>
                {
                    new()
                    {
                        Id = Guid.NewGuid(),
                        Name = "Admin",
                        Permissions = new List<ApplicationPermission> { new(PermissionIdentifiers.ReadStatistics) }
                    }
                }
            };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var tmpl = new TemplateOwner { Id = "templ-any", userID = user.Id.ToString(), groupID = new List<string>(), templateModel = new TemplateModel { Name = "T" }, version = 1 };
            var resp = CreateTemplateSearchResp(tmpl);

            Func<SearchDescriptor<TemplateOwner>, ISearchRequest> capturedQuery = null;
            osClient.SearchAsync(
                    Arg.Do<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(f => capturedQuery = f),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            await controller.GetAllTemplatesForStatistics(osClient);

            Assert.NotNull(capturedQuery);
            AssertQueryExcludesDeleted(capturedQuery);
        }

        [Fact]
        public async Task ParentReadStatistics_AllowsAccessToChildTemplates()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasReadStatistics: true, parentHasReadChildGroupStatistics: true);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var tmpl = new TemplateOwner { Id = "templ-child", userID = user.Id.ToString(), groupID = new List<string> { child.Id.ToString() }, templateModel = new TemplateModel { Name = "T" }, version = 1 };
            var authorizedGroupIds = GroupAccessHelper.GetStatisticGroupIds(user, db, includeChildGroups: true)
                .Select(g => g.ToString()).ToList();
            SetupOsClientForTemplateSearch(osClient, authorizedGroupIds, tmpl);

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.GetAllTemplatesForStatistics(osClient);
            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var docs = Assert.IsAssignableFrom<IEnumerable<TemplateOwnerWithGroups>>(ok.Value);
            Assert.Contains(docs, d => d.Id == "templ-child");
        }

        [Fact]
        public async Task DirectGroupReadStatistics_AllowsAccessToGroupTemplates()
        {
            using var db = CreateInMemoryDb();
            var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
            var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentRole", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
            parent.Roles.Add(parentRole);

            var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };
            var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildRole", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
            childRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadStatistics));
            child.Roles.Add(childRole);

            var link = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child, AllowedTemplateIdsToView = new List<string>(), AllowedTemplateIdsToEvaluate = new List<string>() };
            parent.Children = new List<GroupParentChildLink> { link };
            child.Parents = new List<GroupParentChildLink> { link };

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u2", Name = "User2", FirstName = "User", LastName = "Two", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { childRole } };
            childRole.RoleUserMembers.Add(user);

            db.Groups.Add(parent); db.Groups.Add(child); db.GroupRoles.Add(parentRole); db.GroupRoles.Add(childRole); db.GroupParentChildLinks.Add(link); db.UserEntities.Add(user); db.SaveChanges();

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var tmpl = new TemplateOwner { Id = "templ-child-2", userID = user.Id.ToString(), groupID = new List<string> { child.Id.ToString() }, templateModel = new TemplateModel { Name = "T2" }, version = 1 };
            var authorizedGroupIdsChild = GroupAccessHelper.GetStatisticGroupIds(user, db, includeChildGroups: true)
                .Select(g => g.ToString()).ToList();
            SetupOsClientForTemplateSearch(osClient, authorizedGroupIdsChild, tmpl);

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.GetAllTemplatesForStatistics(osClient);
            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var docs = Assert.IsAssignableFrom<IEnumerable<TemplateOwnerWithGroups>>(ok.Value);
            Assert.Contains(docs, d => d.Id == "templ-child-2");
        }

        [Fact]
        public async Task NoReadStatistics_ReturnsForbid()
        {
            using var db = CreateInMemoryDb();
            // Without ReadStatistics
            var parent = new Group { Id = Guid.NewGuid(), Name = "Parent", Roles = new List<GroupRole>() };
            var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentRole", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
            parent.Roles.Add(parentRole);

            var child = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };
            var childRole = new GroupRole { Id = Guid.NewGuid(), Name = "ChildRole", Group = child, GroupId = child.Id, Permissions = new List<GroupPermission>() };
            child.Roles.Add(childRole);

            var link = new GroupParentChildLink { ParentId = parent.Id, Parent = parent, ChildId = child.Id, Child = child, AllowedTemplateIdsToView = new List<string>(), AllowedTemplateIdsToEvaluate = new List<string>() };
            parent.Children = new List<GroupParentChildLink> { link };
            child.Parents = new List<GroupParentChildLink> { link };

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u3", Name = "User3", FirstName = "User", LastName = "Three", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRole } };
            parentRole.RoleUserMembers.Add(user);

            db.Groups.Add(parent); db.Groups.Add(child); db.GroupRoles.Add(parentRole); db.GroupRoles.Add(childRole); db.GroupParentChildLinks.Add(link); db.UserEntities.Add(user); db.SaveChanges();

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.GetAllTemplatesForStatistics(osClient);
            Assert.IsType<ForbidResult>(action.Result);
        }

        [Fact]
        public async Task MultipleAuthorizedGroups_ReturnsTemplatesFromAll()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasReadStatistics: true, parentHasReadChildGroupStatistics: true);

            var groupC = new Group { Id = Guid.NewGuid(), Name = "C", Roles = new List<GroupRole>() };
            var roleC = new GroupRole { Id = Guid.NewGuid(), Name = "RoleC", Group = groupC, GroupId = groupC.Id, Permissions = new List<GroupPermission>() };
            roleC.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadStatistics));
            groupC.Roles.Add(roleC);
            roleC.RoleUserMembers.Add(user);
            user.GroupRoles = user.GroupRoles.Append(roleC).ToList();

            db.Groups.Add(groupC); db.GroupRoles.Add(roleC); db.SaveChanges();

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var tmplB = new TemplateOwner { Id = "templ-b", userID = user.Id.ToString(), groupID = new List<string> { child.Id.ToString() }, templateModel = new TemplateModel { Name = "TB" }, version = 1 };
            var tmplC = new TemplateOwner { Id = "templ-c", userID = user.Id.ToString(), groupID = new List<string> { groupC.Id.ToString() }, templateModel = new TemplateModel { Name = "TC" }, version = 1 };

            var authorizedGroupIdsMulti = GroupAccessHelper.GetStatisticGroupIds(user, db, includeChildGroups: true)
                .Select(g => g.ToString()).ToList();
            SetupOsClientForTemplateSearch(osClient, authorizedGroupIdsMulti, tmplB, tmplC);

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.GetAllTemplatesForStatistics(osClient);
            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var docs = Assert.IsAssignableFrom<IEnumerable<TemplateOwnerWithGroups>>(ok.Value);
            Assert.Contains(docs, d => d.Id == "templ-b");
            Assert.Contains(docs, d => d.Id == "templ-c");
        }

        [Fact]
        public async Task ParentReadStatistics_WithoutReadChildGroupStatistics_DoesNotReturnChildTemplates()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasReadStatistics: true, parentHasReadChildGroupStatistics: false);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            // Not returned, because ReadChildGroupStatistics is missing.
            var tmplChild = new TemplateOwner { Id = "templ-child-noedit", userID = user.Id.ToString(), groupID = new List<string> { child.Id.ToString() }, templateModel = new TemplateModel { Name = "TC" }, version = 1 };

            var authorizedGroupIds = GroupAccessHelper.GetStatisticGroupIds(user, db, includeChildGroups: true)
                .Select(g => g.ToString()).ToList();
            SetupOsClientForTemplateSearch(osClient, authorizedGroupIds, tmplChild);

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.GetAllTemplatesForStatistics(osClient);
            if (action.Result is NotFoundResult)
            {
                return;
            }
            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var docs = Assert.IsAssignableFrom<IEnumerable<TemplateOwner>>(ok.Value);
            Assert.DoesNotContain(docs, d => d.Id == "templ-child-noedit");
        }

        [Fact]
        public async Task ParentReadStatistics_WithoutReadChildGroupStatistics_ReturnsParentTemplatesOnly()
        {
            using var db = CreateInMemoryDb();
            var (user, parent, child, link) = SeedParentChildAndUser(db, parentHasReadStatistics: true, parentHasReadChildGroupStatistics: false);

            var logger = Substitute.For<ILogger<TemplateController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<Minio.IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<Minio.DataModel.Args.BucketExistsArgs>()).Returns(Task.FromResult(true));

            var tmplParent = new TemplateOwner { Id = "templ-parent-ok", userID = user.Id.ToString(), groupID = new List<string> { parent.Id.ToString() }, templateModel = new TemplateModel { Name = "TP" }, version = 1 };
            var tmplChild = new TemplateOwner { Id = "templ-child-noedit-2", userID = user.Id.ToString(), groupID = new List<string> { child.Id.ToString() }, templateModel = new TemplateModel { Name = "TC2" }, version = 1 };

            var authorizedGroupIds = GroupAccessHelper.GetStatisticGroupIds(user, db, includeChildGroups: true)
                .Select(g => g.ToString()).ToList();
            SetupOsClientForTemplateSearch(osClient, authorizedGroupIds, tmplParent, tmplChild);

            var controller = new TemplateController(logger, minio, osClient, db, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.GetAllTemplatesForStatistics(osClient);
            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var docs = Assert.IsAssignableFrom<IEnumerable<TemplateOwnerWithGroups>>(ok.Value);
            Assert.Contains(docs, d => d.Id == "templ-parent-ok");
            Assert.DoesNotContain(docs, d => d.Id == "templ-child-noedit-2");
        }
    }
}