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
using Xunit;

namespace API.Tests.Protocol
{
    public class UnitTestProtocol_ExtraCases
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

        private static (UserEntity user, Group group) SeedUserWithGroup(ApplicationDbContext db, bool grantManage = false)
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

            if (grantManage) role.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageProtocols));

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

        private static ISearchResponse<ProtocolOwner> CreateProtocolSearchResp(ProtocolOwner po)
        {
            var hit = Substitute.For<IHit<ProtocolOwner>>();
            hit.Id.Returns(po.Id);
            hit.Source.Returns(po);
            var resp = Substitute.For<ISearchResponse<ProtocolOwner>>();
            resp.IsValid.Returns(true);
            resp.Documents.Returns(new List<ProtocolOwner> { po });
            resp.Hits.Returns(new List<IHit<ProtocolOwner>> { hit });
            return resp;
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

        [Fact]
        public async Task GetTempPDF_ReturnsForbid_WhenUserLacksAccess()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantManage: false);

            var logger = Substitute.For<ILogger<ProtocolController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

            var otherGroupId = Guid.NewGuid();
            var po = new ProtocolOwner
            {
                Id = "p1",
                userID = Guid.NewGuid().ToString(),
                groupID = new List<string> { otherGroupId.ToString() },
                ProtocolModel = new ProtocolModel { Id = "tmpl-1", version = 1, State = ProtocolState.Approved, Schema = new List<FilledSchema>() }
            };

            var resp = CreateProtocolSearchResp(po);
            osClient.SearchAsync<ProtocolOwner>(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var controller = new ProtocolController(logger, osClient, db, minio, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.GetTempPDF("p1");
            Assert.IsType<ForbidResult>(action);
        }

        [Fact]
        public async Task GetTempPDF_ReturnsFile_WhenSignedPdfExists()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantManage: true);

            var logger = Substitute.For<ILogger<ProtocolController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

            var po = new ProtocolOwner
            {
                Id = "p2",
                userID = user.Id.ToString(),
                groupID = new List<string> { group.Id.ToString() },
                ProtocolModel = new ProtocolModel
                {
                    Id = "tmpl-1",
                    version = 1,
                    State = ProtocolState.Approved,
                    Schema = new List<FilledSchema>
                    {
                        new FilledSchema
                        {
                            Name = "S",
                            Elements = new List<FilledElements>
                            {
                                new FilledElements { ID = "e1", Value = new List<string?> { "v" } }
                            },
                            comment = ""
                        }
                    }
                }
            };

            var resp = CreateProtocolSearchResp(po);
            osClient.SearchAsync<ProtocolOwner>(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var tmpl = new TemplateOwner
            {
                Id = "tmpl-1",
                templateModel = new TemplateModel
                {
                    Name = "T",
                    ApprovalProcess = true,
                    Language = "en",
                    NameFieldOfProtocol = new List<string> { "e1" },
                    Schema = new List<Schema>
                    {
                        new Schema
                        {
                            Name = "S",
                            Elements = new List<Element>
                            {
                                new Element { ID = "e1", Name = "E1", Type = "Text" }
                            }
                        }
                    }
                },
                version = 1,
                groupID = new List<string> { group.Id.ToString() }
            };
            var tmplResp = CreateTemplateSearchResp(tmpl);
            osClient.SearchAsync<TemplateOwner>(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(tmplResp));

            // Returns the signed PDF through the callback of GetObjectArgs.
            var signedBytes = new byte[] { 1, 2, 3, 4 };
            minio.When(m => m.GetObjectAsync(Arg.Any<GetObjectArgs>(), Arg.Any<CancellationToken>()))
                .Do(callInfo =>
                {
                    var args = callInfo.Arg<GetObjectArgs>();
                    var ms = new System.IO.MemoryStream(signedBytes);

                    var type = args.GetType();
                    var members = new List<System.Reflection.MemberInfo>();
                    members.AddRange(type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public));
                    members.AddRange(type.GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public));

                    foreach (var m in members)
                    {
                        object? value = null;
                        try
                        {
                            if (m is System.Reflection.FieldInfo fi) value = fi.GetValue(args);
                            else if (m is System.Reflection.PropertyInfo pi && pi.CanRead) value = pi.GetValue(args);
                        }
                        catch { }

                        if (value is Delegate d)
                        {
                            var parms = d.Method.GetParameters();
                            if (parms.Length >= 1 && typeof(System.IO.Stream).IsAssignableFrom(parms[0].ParameterType))
                            {
                                var res = d.DynamicInvoke(ms);
                                if (res is System.Threading.Tasks.Task t)
                                {
                                    t.GetAwaiter().GetResult();
                                }
                                return;
                            }
                        }
                    }
                });

            var controller = new ProtocolController(logger, osClient, db, minio, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var action = await controller.GetTempPDF("p2");
            var ok = Assert.IsType<FileContentResult>(action);
            Assert.Equal("application/pdf", ok.ContentType);
            Assert.Contains("p2", ok.FileDownloadName);
            Assert.True(ok.FileContents?.Length > 0);
        }

        [Fact]
        public async Task UpdateApprovalState_OwnerCanSetInApproval_And_NonOwnerCannot()
        {
            using var db = CreateInMemoryDb();
            var (owner, group) = SeedUserWithGroup(db, grantManage: true);
            var otherRole = new GroupRole { Id = Guid.NewGuid(), Name = "R2", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission> { new GroupPermission(PermissionIdentifiers.ManageProtocols) } };
            group.Roles.Add(otherRole);
            var nonOwner = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u2", Name = "Other", FirstName = "Other", LastName = "User", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { otherRole } };
            otherRole.RoleUserMembers.Add(nonOwner);
            db.GroupRoles.Add(otherRole); db.UserEntities.Add(nonOwner); db.SaveChanges();

            var logger = Substitute.For<ILogger<ProtocolController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

            // The owner sends the protocol for approval.
            var po = new ProtocolOwner
            {
                Id = "p3",
                userID = owner.Id.ToString(),
                groupID = new List<string> { group.Id.ToString() },
                ProtocolModel = new ProtocolModel { Id = "tmpl-1", version = 1, State = ProtocolState.NotApproved, Schema = new List<FilledSchema>() }
            };

            var resp = CreateProtocolSearchResp(po);
            osClient.SearchAsync<ProtocolOwner>(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var tmpl = new TemplateOwner { Id = "tmpl-1", templateModel = new TemplateModel { ApprovalProcess = true }, version = 1, groupID = new List<string> { group.Id.ToString() } };
            var tmplResp = CreateTemplateSearchResp(tmpl);
            osClient.SearchAsync<TemplateOwner>(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(tmplResp));

            var upd = Substitute.For<UpdateResponse<ProtocolOwner>>();
            upd.IsValid.Returns(true);
            osClient.UpdateAsync<ProtocolOwner>(Arg.Any<DocumentPath<ProtocolOwner>>(), Arg.Any<Func<UpdateDescriptor<ProtocolOwner, ProtocolOwner>, IUpdateRequest<ProtocolOwner, ProtocolOwner>>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((UpdateResponse<ProtocolOwner>)upd));

            var ownerController = new ProtocolController(logger, osClient, db, minio, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(owner) }
            };

            var resOwner = await ownerController.UpdateApprovalState("p3", ProtocolState.InApproval);
            Assert.IsType<OkResult>(resOwner);

            var nonOwnerController = new ProtocolController(logger, osClient, db, minio, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(nonOwner) }
            };

            var resNonOwner = await nonOwnerController.UpdateApprovalState("p3", ProtocolState.InApproval);
            Assert.IsType<ForbidResult>(resNonOwner);

            var resTwoNonOwner = await nonOwnerController.UpdateApprovalState("p3", ProtocolState.NotApproved);
            Assert.IsType<OkResult>(resTwoNonOwner);

            var resTwoOwner = await ownerController.UpdateApprovalState("p3", ProtocolState.InApproval);
            Assert.IsType<OkResult>(resOwner);

            var resThreeNonOwner = await nonOwnerController.UpdateApprovalState("p3", ProtocolState.NotApproved);
            Assert.IsType<OkResult>(resThreeNonOwner);
        }

        [Fact]
        public async Task UpsertCategoryComments_UpdatesComments_WhenAuthorized_And_Valid()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantManage: true);

            var logger = Substitute.For<ILogger<ProtocolController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

            var schema = new List<FilledSchema>
            {
                new FilledSchema { Elements = new List<FilledElements>(), comment = "" },
                new FilledSchema { Elements = new List<FilledElements>(), comment = "" }
            };

            var po = new ProtocolOwner
            {
                Id = "p4",
                userID = Guid.NewGuid().ToString(),
                groupID = new List<string> { group.Id.ToString() },
                ProtocolModel = new ProtocolModel { Id = "tmpl-1", version = 1, State = ProtocolState.InApproval, Schema = schema }
            };

            var resp = CreateProtocolSearchResp(po);
            osClient.SearchAsync<ProtocolOwner>(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var upd = Substitute.For<UpdateResponse<ProtocolOwner>>();
            upd.IsValid.Returns(true);
            osClient.UpdateAsync<ProtocolOwner>(Arg.Any<DocumentPath<ProtocolOwner>>(), Arg.Any<Func<UpdateDescriptor<ProtocolOwner, ProtocolOwner>, IUpdateRequest<ProtocolOwner, ProtocolOwner>>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((UpdateResponse<ProtocolOwner>)upd));

            var controller = new ProtocolController(logger, osClient, db, minio, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var body = new ProtocolController.UpsertCommentsRequest(new List<ProtocolController.CategoryCommentDto>
            {
                new ProtocolController.CategoryCommentDto(0, "  Hello "),
                new ProtocolController.CategoryCommentDto(1, "World")
            });

            var res = await controller.UpsertCategoryComments("p4", body);
            Assert.IsType<OkResult>(res);
            Assert.Equal("Hello", po.ProtocolModel.Schema[0].comment);
            Assert.Equal("World", po.ProtocolModel.Schema[1].comment);
        }

        [Fact]
        public async Task UpsertCategoryComments_UpdatesComments_WhenNotAuthorized_But_Valid()
        {
            using var db = CreateInMemoryDb();
            var (user, group) = SeedUserWithGroup(db, grantManage: false);

            var logger = Substitute.For<ILogger<ProtocolController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

            var schema = new List<FilledSchema>
            {
                new FilledSchema { Elements = new List<FilledElements>(), comment = "" },
                new FilledSchema { Elements = new List<FilledElements>(), comment = "" }
            };

            var po = new ProtocolOwner
            {
                Id = "p4",
                userID = Guid.NewGuid().ToString(),
                groupID = new List<string> { group.Id.ToString() },
                ProtocolModel = new ProtocolModel { Id = "tmpl-1", version = 1, State = ProtocolState.InApproval, Schema = schema }
            };

            var resp = CreateProtocolSearchResp(po);
            osClient.SearchAsync<ProtocolOwner>(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var upd = Substitute.For<UpdateResponse<ProtocolOwner>>();
            upd.IsValid.Returns(true);
            osClient.UpdateAsync<ProtocolOwner>(Arg.Any<DocumentPath<ProtocolOwner>>(), Arg.Any<Func<UpdateDescriptor<ProtocolOwner, ProtocolOwner>, IUpdateRequest<ProtocolOwner, ProtocolOwner>>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((UpdateResponse<ProtocolOwner>)upd));

            var controller = new ProtocolController(logger, osClient, db, minio, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(user) }
            };

            var body = new ProtocolController.UpsertCommentsRequest(new List<ProtocolController.CategoryCommentDto>
            {
                new ProtocolController.CategoryCommentDto(0, "  Hello "),
                new ProtocolController.CategoryCommentDto(1, "World")
            });

            var res = await controller.UpsertCategoryComments("p4", body);
            Assert.IsType<ForbidResult>(res);
        }

        [Fact]
        public async Task UpdateApprovalState_AllowsWhenParentAllowsEvaluation()
        {
            using var db = CreateInMemoryDb();

            var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentRole", GroupId = Guid.NewGuid(), Permissions = new List<GroupPermission> { new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols) } };
            var parentGroup = new Group { Id = parentRole.GroupId, Name = "Parent", Roles = new List<GroupRole> { parentRole } };
            parentRole.Group = parentGroup;

            var childGroup = new Group { Id = Guid.NewGuid(), Name = "Child", Roles = new List<GroupRole>() };

            var actingUser = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "up", Name = "Act", FirstName = "Act", LastName = "User", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRole } };
            parentRole.RoleUserMembers.Add(actingUser);

            var owner = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "owner", Name = "Owner", FirstName = "O", LastName = "Wner", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };

            db.Groups.Add(parentGroup); db.Groups.Add(childGroup); db.GroupRoles.Add(parentRole); db.UserEntities.Add(actingUser); db.UserEntities.Add(owner);

            var templateId = "tmpl-eval";
            db.GroupParentChildLinks.Add(new GroupParentChildLink { ParentId = parentGroup.Id, ChildId = childGroup.Id, AllowedTemplateIdsToView = new List<string> { templateId } });
            db.SaveChanges();

            var logger = Substitute.For<ILogger<ProtocolController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

            // The parent group may reject this protocol.
            var po = new ProtocolOwner
            {
                Id = "pp-eval-1",
                userID = owner.Id.ToString(),
                groupID = new List<string> { childGroup.Id.ToString() },
                ProtocolModel = new ProtocolModel { Id = templateId, version = 1, State = ProtocolState.InApproval, Schema = new List<FilledSchema>() }
            };

            var resp = CreateProtocolSearchResp(po);
            osClient.SearchAsync<ProtocolOwner>(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var tmpl = new TemplateOwner { Id = templateId, templateModel = new TemplateModel { ApprovalProcess = true }, version = 1, groupID = new List<string> { parentGroup.Id.ToString() } };
            var tmplResp = CreateTemplateSearchResp(tmpl);
            osClient.SearchAsync<TemplateOwner>(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(tmplResp));

            var upd = Substitute.For<UpdateResponse<ProtocolOwner>>(); upd.IsValid.Returns(true);
            osClient.UpdateAsync<ProtocolOwner>(Arg.Any<DocumentPath<ProtocolOwner>>(), Arg.Any<Func<UpdateDescriptor<ProtocolOwner, ProtocolOwner>, IUpdateRequest<ProtocolOwner, ProtocolOwner>>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((UpdateResponse<ProtocolOwner>)upd));

            var controller = new ProtocolController(logger, osClient, db, minio, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(actingUser) }
            };

            var res = await controller.UpdateApprovalState(po.Id, ProtocolState.NotApproved);
            Assert.IsType<OkResult>(res);
        }

        [Fact]
        public async Task UpdateApprovalState_DeniesWhenParentDoesNotAllow()
        {
            using var db = CreateInMemoryDb();

            // The template is not shared, so it is forbidden.
            var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "ParentRole2", GroupId = Guid.NewGuid(), Permissions = new List<GroupPermission> { new GroupPermission(PermissionIdentifiers.ManageProtocols) } };
            var parentGroup = new Group { Id = parentRole.GroupId, Name = "Parent2", Roles = new List<GroupRole> { parentRole } };
            parentRole.Group = parentGroup;
            var childGroup = new Group { Id = Guid.NewGuid(), Name = "Child2", Roles = new List<GroupRole>() };

            var actingUser = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "up2", Name = "Act2", FirstName = "Act2", LastName = "User2", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRole } };
            parentRole.RoleUserMembers.Add(actingUser);

            db.Groups.Add(parentGroup); db.Groups.Add(childGroup); db.GroupRoles.Add(parentRole); db.UserEntities.Add(actingUser);

            // Without this template
            var templateId = "tmpl-eval-2";
            db.GroupParentChildLinks.Add(new GroupParentChildLink { ParentId = parentGroup.Id, ChildId = childGroup.Id, AllowedTemplateIdsToEvaluate = new List<string> { "other" } });
            db.SaveChanges();

            var logger = Substitute.For<ILogger<ProtocolController>>();
            var osClient = Substitute.For<IOpenSearchClient>();
            var minio = Substitute.For<IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

            var owner = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "owner2", Name = "Owner2", FirstName = "O2", LastName = "W2", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };

            var po = new ProtocolOwner
            {
                Id = "pp-eval-2",
                userID = owner.Id.ToString(),
                groupID = new List<string> { childGroup.Id.ToString() },
                ProtocolModel = new ProtocolModel { Id = templateId, version = 1, State = ProtocolState.InApproval, Schema = new List<FilledSchema>() }
            };

            var resp = CreateProtocolSearchResp(po);
            osClient.SearchAsync<ProtocolOwner>(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var tmpl = new TemplateOwner { Id = templateId, templateModel = new TemplateModel { ApprovalProcess = true }, version = 1, groupID = new List<string> { parentGroup.Id.ToString() } };
            var tmplResp = CreateTemplateSearchResp(tmpl);
            osClient.SearchAsync<TemplateOwner>(Arg.Any<Func<SearchDescriptor<TemplateOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(tmplResp));

            var controller = new ProtocolController(logger, osClient, db, minio, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(actingUser) }
            };

            var res = await controller.UpdateApprovalState(po.Id, ProtocolState.NotApproved);
            Assert.IsType<BadRequestObjectResult>(res);
        }

        [Fact]
        public async Task UpsertCategoryComments_AllowsWhenParentAllowsEvaluation()
        {
            using var db = CreateInMemoryDb();

            var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "PR3", GroupId = Guid.NewGuid(), Permissions = new List<GroupPermission> { new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols) } };
            var parentGroup = new Group { Id = parentRole.GroupId, Name = "Parent3", Roles = new List<GroupRole> { parentRole } };
            parentRole.Group = parentGroup;
            var childGroup = new Group { Id = Guid.NewGuid(), Name = "Child3", Roles = new List<GroupRole>() };
            var actingUser = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u3", Name = "A3", FirstName = "A3", LastName = "User3", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRole } };
            parentRole.RoleUserMembers.Add(actingUser);
            db.Groups.Add(parentGroup); db.Groups.Add(childGroup); db.GroupRoles.Add(parentRole); db.UserEntities.Add(actingUser);

            var templateId = "tmpl-3";
            db.GroupParentChildLinks.Add(new GroupParentChildLink { ParentId = parentGroup.Id, ChildId = childGroup.Id, AllowedTemplateIdsToView = new List<string> { templateId } });
            db.SaveChanges();

            var schema = new List<FilledSchema>
            {
                new FilledSchema { Elements = new List<FilledElements>(), comment = "" }
            };

            var po = new ProtocolOwner
            {
                Id = "p-up-3",
                userID = Guid.NewGuid().ToString(),
                groupID = new List<string> { childGroup.Id.ToString() },
                ProtocolModel = new ProtocolModel { Id = templateId, version = 1, State = ProtocolState.InApproval, Schema = schema }
            };

            var resp = CreateProtocolSearchResp(po);
            var osClient = Substitute.For<IOpenSearchClient>();
            osClient.SearchAsync<ProtocolOwner>(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var logger = Substitute.For<ILogger<ProtocolController>>();
            var minio = Substitute.For<IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

            var upd = Substitute.For<UpdateResponse<ProtocolOwner>>(); upd.IsValid.Returns(true);
            osClient.UpdateAsync<ProtocolOwner>(Arg.Any<DocumentPath<ProtocolOwner>>(), Arg.Any<Func<UpdateDescriptor<ProtocolOwner, ProtocolOwner>, IUpdateRequest<ProtocolOwner, ProtocolOwner>>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((UpdateResponse<ProtocolOwner>)upd));

            var controller = new ProtocolController(logger, osClient, db, minio, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(actingUser) }
            };

            var body = new ProtocolController.UpsertCommentsRequest(new List<ProtocolController.CategoryCommentDto>
            {
                new ProtocolController.CategoryCommentDto(0, "ok")
            });

            var res = await controller.UpsertCategoryComments(po.Id, body);
            Assert.IsType<OkResult>(res);
            Assert.Equal("ok", po.ProtocolModel.Schema[0].comment);
        }

        [Fact]
        public async Task UpsertCategoryComments_DeniesWhenParentDoesNotAllow()
        {
            using var db = CreateInMemoryDb();

            var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "PR4", GroupId = Guid.NewGuid(), Permissions = new List<GroupPermission> { new GroupPermission(PermissionIdentifiers.ManageChildGroupProtocols) } };
            var parentGroup = new Group { Id = parentRole.GroupId, Name = "Parent4", Roles = new List<GroupRole> { parentRole } };
            parentRole.Group = parentGroup;
            var childGroup = new Group { Id = Guid.NewGuid(), Name = "Child4", Roles = new List<GroupRole>() };
            var actingUser = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u4", Name = "A4", FirstName = "A4", LastName = "User4", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRole } };
            parentRole.RoleUserMembers.Add(actingUser);
            db.Groups.Add(parentGroup); db.Groups.Add(childGroup); db.GroupRoles.Add(parentRole); db.UserEntities.Add(actingUser);

            // Without templates that can be evaluated
            var templateId = "tmpl-4";
            db.GroupParentChildLinks.Add(new GroupParentChildLink { ParentId = parentGroup.Id, ChildId = childGroup.Id, AllowedTemplateIdsToEvaluate = new List<string> { "x" } });
            db.SaveChanges();

            var schema = new List<FilledSchema>
            {
                new FilledSchema { Elements = new List<FilledElements>(), comment = "" }
            };

            var po = new ProtocolOwner
            {
                Id = "p-up-4",
                userID = Guid.NewGuid().ToString(),
                groupID = new List<string> { childGroup.Id.ToString() },
                ProtocolModel = new ProtocolModel { Id = templateId, version = 1, State = ProtocolState.InApproval, Schema = schema }
            };

            var resp = CreateProtocolSearchResp(po);
            var osClient = Substitute.For<IOpenSearchClient>();
            osClient.SearchAsync<ProtocolOwner>(Arg.Any<Func<SearchDescriptor<ProtocolOwner>, ISearchRequest>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(resp));

            var logger = Substitute.For<ILogger<ProtocolController>>();
            var minio = Substitute.For<IMinioClient>();
            var mediator = Substitute.For<IMediator>();
            minio.BucketExistsAsync(Arg.Any<BucketExistsArgs>()).Returns(Task.FromResult(true));

            var upd = Substitute.For<UpdateResponse<ProtocolOwner>>(); upd.IsValid.Returns(true);
            osClient.UpdateAsync<ProtocolOwner>(Arg.Any<DocumentPath<ProtocolOwner>>(), Arg.Any<Func<UpdateDescriptor<ProtocolOwner, ProtocolOwner>, IUpdateRequest<ProtocolOwner, ProtocolOwner>>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult((UpdateResponse<ProtocolOwner>)upd));

            var controller = new ProtocolController(logger, osClient, db, minio, mediator)
            {
                ControllerContext = new ControllerContext { HttpContext = CreateHttpContextFor(actingUser) }
            };

            var body = new ProtocolController.UpsertCommentsRequest(new List<ProtocolController.CategoryCommentDto>
            {
                new ProtocolController.CategoryCommentDto(0, "nope")
            });

            var res = await controller.UpsertCategoryComments(po.Id, body);
            Assert.IsType<ForbidResult>(res);
        }
    }
}
