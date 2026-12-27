using System;
using System.Linq;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using API.Controllers;
using API.Data;
using API.Data.Mappers.GroupMapperDTOs;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace API.Tests.GroupTests
{
    public class UnitTestGroupCreationEndpoints
    {
        private static ApplicationDbContext CreateInMemoryDb()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            return new ApplicationDbContext(options);
        }

        private static IConfiguration GetTestConfiguration() => new ConfigurationBuilder().Build();

        [Fact]
        public async Task CreateChildAndAddToExistingGroup_CreatesChildAndLink()
        {
            using var db = CreateInMemoryDb();

            var parent = new Group { Id = Guid.NewGuid(), Name = "P", Roles = new List<GroupRole>() };
            var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "PR", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.CreateGroup));
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
            parent.Roles.Add(parentRole);

            var user = new UserEntity
            {
                Id = Guid.NewGuid(),
                AuthProvider = "test",
                AuthProviderUserId = "u",
                Name = "U",
                OwnedGroups = new List<Group>(),
                AppRoles = Array.Empty<ApplicationRole>(),
                GroupRoles = new List<GroupRole> { parentRole }
            };
            parentRole.RoleUserMembers.Add(user);

            db.Groups.Add(parent);
            db.GroupRoles.Add(parentRole);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.createChildAndAddToExistingGroup(parent.Id, "NewChild");

            var childLink = db.GroupParentChildLinks.FirstOrDefault(l => l.ParentId == parent.Id);
            Assert.NotNull(childLink);
            var child = db.Groups.Find(childLink.ChildId);
            Assert.NotNull(child);
            Assert.Equal("NewChild", child.Name);
        }

        [Fact]
        public async Task AddExistingChildToParent_MovesChild_WhenChildHasNoChildren()
        {
            using var db = CreateInMemoryDb();

            var parentA = new Group { Id = Guid.NewGuid(), Name = "A", Roles = new List<GroupRole>() };
            var parentB = new Group { Id = Guid.NewGuid(), Name = "B", Roles = new List<GroupRole>() };
            var child = new Group { Id = Guid.NewGuid(), Name = "C", Roles = new List<GroupRole>() };

            var linkOld = new GroupParentChildLink { ParentId = parentA.Id, Parent = parentA, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };
            parentA.Children = new List<GroupParentChildLink> { linkOld };
            child.Parents = new List<GroupParentChildLink> { linkOld };

            var parentRoleA = new GroupRole { Id = Guid.NewGuid(), Name = "RA", Group = parentA, GroupId = parentA.Id, Permissions = new List<GroupPermission>() };
            parentRoleA.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
            parentA.Roles.Add(parentRoleA);

            var parentRoleB = new GroupRole { Id = Guid.NewGuid(), Name = "RB", Group = parentB, GroupId = parentB.Id, Permissions = new List<GroupPermission>() };
            parentRoleB.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
            parentB.Roles.Add(parentRoleB);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u2", Name = "U2", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRoleA, parentRoleB } };
            var owner = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "owner_u2", Name = "Owner_U2", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            parentA.UserOwnerId = owner.Id;
            parentB.UserOwnerId = owner.Id;
            child.UserOwnerId = owner.Id;
            parentRoleA.RoleUserMembers.Add(user);
            parentRoleB.RoleUserMembers.Add(user);

            db.Groups.AddRange(parentA, parentB, child);
            db.GroupRoles.AddRange(parentRoleA, parentRoleB);
            db.GroupParentChildLinks.Add(linkOld);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            // Moves the group from A to B.
            var res = await controller.AddExistingChildToParent(parentB.Id, child.Id);

            Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == parentA.Id && l.ChildId == child.Id));
            Assert.True(db.GroupParentChildLinks.Any(l => l.ParentId == parentB.Id && l.ChildId == child.Id));
        }

        [Fact]
        public async Task AddExistingChildToParent_Forbid_When_NoPermissionOnTargetParent()
        {
            using var db = CreateInMemoryDb();

            var parentA = new Group { Id = Guid.NewGuid(), Name = "A", Roles = new List<GroupRole>() };
            var parentB = new Group { Id = Guid.NewGuid(), Name = "B", Roles = new List<GroupRole>() };
            var child = new Group { Id = Guid.NewGuid(), Name = "C", Roles = new List<GroupRole>() };

            var linkOld = new GroupParentChildLink { ParentId = parentA.Id, Parent = parentA, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };
            db.Groups.AddRange(parentA, parentB, child);
            db.GroupParentChildLinks.Add(linkOld);

            // Only for A, not for B
            var parentRoleA = new GroupRole { Id = Guid.NewGuid(), Name = "RA", Group = parentA, GroupId = parentA.Id, Permissions = new List<GroupPermission>() };
            parentRoleA.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
            parentA.Roles.Add(parentRoleA);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "ux", Name = "Ux", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRoleA } };
            parentRoleA.RoleUserMembers.Add(user);

            db.GroupRoles.Add(parentRoleA);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.AddExistingChildToParent(parentB.Id, child.Id);

            Assert.True(db.GroupParentChildLinks.Any(l => l.ParentId == parentA.Id && l.ChildId == child.Id));
            Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == parentB.Id && l.ChildId == child.Id));
        }

        [Fact]
        public async Task AddExistingChildToParent_Forbid_When_NoPermissionOnExistingParent()
        {
            using var db = CreateInMemoryDb();

            var parentA = new Group { Id = Guid.NewGuid(), Name = "A", Roles = new List<GroupRole>() };
            var parentB = new Group { Id = Guid.NewGuid(), Name = "B", Roles = new List<GroupRole>() };
            var child = new Group { Id = Guid.NewGuid(), Name = "C", Roles = new List<GroupRole>() };

            var linkOld = new GroupParentChildLink { ParentId = parentA.Id, Parent = parentA, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };
            db.Groups.AddRange(parentA, parentB, child);
            db.GroupParentChildLinks.Add(linkOld);

            // Only for B, not for A
            var parentRoleB = new GroupRole { Id = Guid.NewGuid(), Name = "RB", Group = parentB, GroupId = parentB.Id, Permissions = new List<GroupPermission>() };
            parentRoleB.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
            parentB.Roles.Add(parentRoleB);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "uy", Name = "Uy", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRoleB } };
            parentRoleB.RoleUserMembers.Add(user);

            db.GroupRoles.Add(parentRoleB);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.AddExistingChildToParent(parentB.Id, child.Id);

            Assert.True(db.GroupParentChildLinks.Any(l => l.ParentId == parentA.Id && l.ChildId == child.Id));
            Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == parentB.Id && l.ChildId == child.Id));
        }

        [Fact]
        public async Task AddExistingChildToParent_Conflict_When_ChildHasChildren()
        {
            using var db = CreateInMemoryDb();

            var parentA = new Group { Id = Guid.NewGuid(), Name = "A", Roles = new List<GroupRole>() };
            var parentB = new Group { Id = Guid.NewGuid(), Name = "B", Roles = new List<GroupRole>() };
            var child = new Group { Id = Guid.NewGuid(), Name = "C", Roles = new List<GroupRole>() };
            var grandChild = new Group { Id = Guid.NewGuid(), Name = "D", Roles = new List<GroupRole>() };

            var linkOld = new GroupParentChildLink { ParentId = parentA.Id, Parent = parentA, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };
            var linkChild = new GroupParentChildLink { ParentId = child.Id, Parent = child, ChildId = grandChild.Id, Child = grandChild, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };

            db.Groups.AddRange(parentA, parentB, child, grandChild);
            db.GroupParentChildLinks.AddRange(linkOld, linkChild);

            var parentRoleA = new GroupRole { Id = Guid.NewGuid(), Name = "RA", Group = parentA, GroupId = parentA.Id, Permissions = new List<GroupPermission>() };
            parentRoleA.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
            parentA.Roles.Add(parentRoleA);
            var parentRoleB = new GroupRole { Id = Guid.NewGuid(), Name = "RB", Group = parentB, GroupId = parentB.Id, Permissions = new List<GroupPermission>() };
            parentRoleB.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
            parentB.Roles.Add(parentRoleB);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "uz", Name = "Uz", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRoleA, parentRoleB } };
            parentRoleA.RoleUserMembers.Add(user);
            parentRoleB.RoleUserMembers.Add(user);

            db.GroupRoles.AddRange(parentRoleA, parentRoleB);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.AddExistingChildToParent(parentB.Id, child.Id);

            // Unchanged, because the group already has subgroups.
            Assert.True(db.GroupParentChildLinks.Any(l => l.ParentId == parentA.Id && l.ChildId == child.Id));
            Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == parentB.Id && l.ChildId == child.Id));
        }

        [Fact]
        public async Task CreateChildAndAddToExistingGroup_InitializesNullNavigationProperties()
        {
            using var db = CreateInMemoryDb();

            var parent = new Group { Id = Guid.NewGuid(), Name = "P" };
            var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "PR", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.CreateGroup));
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
            parent.Roles = new List<GroupRole> { parentRole };

            var user = new UserEntity
            {
                Id = Guid.NewGuid(),
                AuthProvider = "test",
                AuthProviderUserId = "u_null",
                Name = "U_null",
                OwnedGroups = new List<Group>(),
                AppRoles = Array.Empty<ApplicationRole>(),
                GroupRoles = new List<GroupRole> { parentRole }
            };
            parentRole.RoleUserMembers.Add(user);

            db.Groups.Add(parent);
            db.GroupRoles.Add(parentRole);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.createChildAndAddToExistingGroup(parent.Id, "NewChildNulls");

            var childLink = db.GroupParentChildLinks.FirstOrDefault(l => l.ParentId == parent.Id);
            Assert.NotNull(childLink);

            var trackedParent = db.Groups
                .Include(g => g.Children)
                .FirstOrDefault(g => g.Id == parent.Id);

            var trackedChild = db.Groups
                .Include(g => g.Parents)
                .FirstOrDefault(g => g.Id == childLink.ChildId);

            Assert.NotNull(trackedParent);
            Assert.NotNull(trackedChild);
            Assert.Equal("NewChildNulls", trackedChild.Name);

            Assert.NotNull(trackedParent.Children);
            Assert.NotNull(trackedChild.Parents);
        }

        [Fact]
        public async Task CreateChildAndAddToExistingGroup_Forbid_When_NoPermission()
        {
            using var db = CreateInMemoryDb();

            var parent = new Group { Id = Guid.NewGuid(), Name = "P_NoPerm", Roles = new List<GroupRole>() };
            db.Groups.Add(parent);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u_noperm", Name = "U_no", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.createChildAndAddToExistingGroup(parent.Id, "ShouldNotCreate");

            Assert.False(db.Groups.Any(g => g.Name == "ShouldNotCreate"));
            Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == parent.Id));
        }

        [Fact]
        public async Task CreateChildAndAddToExistingGroup_Forbid_When_MemberWithoutPermissions()
        {
            using var db = CreateInMemoryDb();

            var parent = new Group { Id = Guid.NewGuid(), Name = "P_MemberNoPerm", Roles = new List<GroupRole>() };

            // Member without any rights
            var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "PR_NOP", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
            parent.Roles.Add(parentRole);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u_member", Name = "U_mem", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRole } };
            parentRole.RoleUserMembers.Add(user);

            db.Groups.Add(parent);
            db.GroupRoles.Add(parentRole);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.createChildAndAddToExistingGroup(parent.Id, "ShouldNotCreate_MemberNoPerm");

            Assert.False(db.Groups.Any(g => g.Name == "ShouldNotCreate_MemberNoPerm"));
            Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == parent.Id));
        }

        [Fact]
        public async Task CreateChildAndAddToExistingGroup_Conflict_When_ParentArchived()
        {
            using var db = CreateInMemoryDb();

            var parent = new Group { Id = Guid.NewGuid(), Name = "P_Archived", IsArchived = true, Roles = new List<GroupRole>() };
            var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "PRA", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.CreateGroup));
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
            parent.Roles.Add(parentRole);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "u_arch", Name = "U_arch", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { parentRole } };
            parentRole.RoleUserMembers.Add(user);

            db.Groups.Add(parent);
            db.GroupRoles.Add(parentRole);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.createChildAndAddToExistingGroup(parent.Id, "NewChildArchived");

            // Not created, because the parent group is archived.
            Assert.False(db.Groups.Any(g => g.Name == "NewChildArchived"));
            Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == parent.Id));
        }

        [Fact]
        public async Task CreateChildAndAddToExistingGroup_BadRequest_When_InvalidInput()
        {
            using var db = CreateInMemoryDb();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            controller.ControllerContext.HttpContext = new DefaultHttpContext();

            var res1 = await controller.createChildAndAddToExistingGroup(Guid.Empty, "X");
            Assert.False(db.Groups.Any(g => g.Name == "X"));

            var res2 = await controller.createChildAndAddToExistingGroup(Guid.NewGuid(), "   ");
            Assert.False(db.Groups.Any(g => string.IsNullOrWhiteSpace(g.Name) == false && g.Name.Trim() == ""));
        }

        [Fact]
        public async Task CreateChildAndAddToExistingGroup_Allow_When_ParentArchived_WithManageGroup()
        {
            using var db = CreateInMemoryDb();

            var parent = new Group { Id = Guid.NewGuid(), Name = "P_arch_ok", IsArchived = true, Roles = new List<GroupRole>() };
            var parentRole = new GroupRole { Id = Guid.NewGuid(), Name = "PR", Group = parent, GroupId = parent.Id, Permissions = new List<GroupPermission>() };
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.CreateGroup));
            parentRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.EditHierarchy));
            parent.Roles.Add(parentRole);

            var appRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "AdminApp", Permissions = new List<ApplicationPermission> { new ApplicationPermission(PermissionIdentifiers.ManageGroup), new ApplicationPermission(PermissionIdentifiers.DeleteGroup) } };

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "ua", Name = "UA", OwnedGroups = new List<Group>(), AppRoles = new List<ApplicationRole> { appRole }, GroupRoles = new List<GroupRole> { parentRole } };
            parentRole.RoleUserMembers.Add(user);

            db.Groups.Add(parent);
            db.GroupRoles.Add(parentRole);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.createChildAndAddToExistingGroup(parent.Id, "AllowedChild");

            // Not created, because the parent group is archived.
            Assert.False(db.Groups.Any(g => g.Name == "AllowedChild"));
        }

        [Fact]
        public async Task AddExistingChildToParent_BadRequest_When_SameParentAndChild()
        {
            using var db = CreateInMemoryDb();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            controller.ControllerContext.HttpContext = new DefaultHttpContext();

            var id = Guid.NewGuid();
            var res = await controller.AddExistingChildToParent(id, id);

            Assert.False(db.GroupParentChildLinks.Any());
        }

        [Fact]
        public async Task AddExistingChildToParent_NotFound_When_MissingEntities()
        {
            using var db = CreateInMemoryDb();

            var parent = new Group { Id = Guid.NewGuid(), Name = "P1", Roles = new List<GroupRole>() };
            var child = new Group { Id = Guid.NewGuid(), Name = "C1", Roles = new List<GroupRole>() };
            // The groups don't exist in the database.

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            controller.ControllerContext.HttpContext = new DefaultHttpContext();

            var res = await controller.AddExistingChildToParent(parent.Id, child.Id);

            Assert.False(db.GroupParentChildLinks.Any());
        }

        [Fact]
        public async Task AddExistingChildToParent_Allows_When_UserHas_GlobalEditHierarchy()
        {
            using var db = CreateInMemoryDb();

            var parentA = new Group { Id = Guid.NewGuid(), Name = "A", Roles = new List<GroupRole>() };
            var parentB = new Group { Id = Guid.NewGuid(), Name = "B", Roles = new List<GroupRole>() };
            var child = new Group { Id = Guid.NewGuid(), Name = "C", Roles = new List<GroupRole>() };

            var linkOld = new GroupParentChildLink { ParentId = parentA.Id, Parent = parentA, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };
            db.Groups.AddRange(parentA, parentB, child);
            db.GroupParentChildLinks.Add(linkOld);

            var appRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "GlobalEdit", Permissions = new List<ApplicationPermission> { new ApplicationPermission(PermissionIdentifiers.EditHierarchy) } };
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "uge", Name = "UGE", OwnedGroups = new List<Group>(), AppRoles = new List<ApplicationRole> { appRole }, GroupRoles = new List<GroupRole>() };
            var ownerGlobal = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "owner_uge", Name = "Owner_UGE", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            parentA.UserOwnerId = ownerGlobal.Id;
            parentB.UserOwnerId = ownerGlobal.Id;
            child.UserOwnerId = ownerGlobal.Id;

            db.UserEntities.Add(user);
            db.UserEntities.Add(ownerGlobal);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.AddExistingChildToParent(parentB.Id, child.Id);

            Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == parentA.Id && l.ChildId == child.Id));
            Assert.True(db.GroupParentChildLinks.Any(l => l.ParentId == parentB.Id && l.ChildId == child.Id));
        }

        [Fact]
        public async Task AddExistingChildToParent_Allows_Move_When_AuthorizedOnAllExistingParents()
        {
            using var db = CreateInMemoryDb();

            var parentA = new Group { Id = Guid.NewGuid(), Name = "A", Roles = new List<GroupRole>() };
            var parentB = new Group { Id = Guid.NewGuid(), Name = "B", Roles = new List<GroupRole>() };
            var parentC = new Group { Id = Guid.NewGuid(), Name = "C", Roles = new List<GroupRole>() };
            var child = new Group { Id = Guid.NewGuid(), Name = "Cld", Roles = new List<GroupRole>() };

            var linkA = new GroupParentChildLink { ParentId = parentA.Id, Parent = parentA, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };
            var linkC = new GroupParentChildLink { ParentId = parentC.Id, Parent = parentC, ChildId = child.Id, Child = child, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };

            db.Groups.AddRange(parentA, parentB, parentC, child);
            db.GroupParentChildLinks.AddRange(linkA, linkC);

            var roleA = new GroupRole { Id = Guid.NewGuid(), Name = "RA", Group = parentA, GroupId = parentA.Id, Permissions = new List<GroupPermission> { new GroupPermission(PermissionIdentifiers.EditHierarchy) } };
            var roleC = new GroupRole { Id = Guid.NewGuid(), Name = "RC", Group = parentC, GroupId = parentC.Id, Permissions = new List<GroupPermission> { new GroupPermission(PermissionIdentifiers.EditHierarchy) } };
            var roleB = new GroupRole { Id = Guid.NewGuid(), Name = "RB", Group = parentB, GroupId = parentB.Id, Permissions = new List<GroupPermission> { new GroupPermission(PermissionIdentifiers.EditHierarchy) } };

            parentA.Roles.Add(roleA);
            parentB.Roles.Add(roleB);
            parentC.Roles.Add(roleC);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "um", Name = "UM", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { roleA, roleB, roleC } };
            var ownerMove = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "owner_um", Name = "Owner_UM", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            parentA.UserOwnerId = ownerMove.Id;
            parentB.UserOwnerId = ownerMove.Id;
            parentC.UserOwnerId = ownerMove.Id;
            child.UserOwnerId = ownerMove.Id;
            roleA.RoleUserMembers.Add(user);
            roleB.RoleUserMembers.Add(user);
            roleC.RoleUserMembers.Add(user);

            db.GroupRoles.AddRange(roleA, roleB, roleC);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.AddExistingChildToParent(parentB.Id, child.Id);

            Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == parentA.Id && l.ChildId == child.Id));
            Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == parentC.Id && l.ChildId == child.Id));
            Assert.True(db.GroupParentChildLinks.Any(l => l.ParentId == parentB.Id && l.ChildId == child.Id));
        }

        [Fact]
        public async Task CreateGroup_Allows_When_UserHasPermission()
        {
            using var db = CreateInMemoryDb();

            var appRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "CreatorApp", Permissions = new List<ApplicationPermission> { new ApplicationPermission(PermissionIdentifiers.CreateGroup) } };
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "uc", Name = "UC", OwnedGroups = new List<Group>(), AppRoles = new List<ApplicationRole> { appRole }, GroupRoles = new List<GroupRole>() };

            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.CreateGroup("NewCreatedGroup");

            Assert.True(db.Groups.Any(g => g.Name == "NewCreatedGroup"));
            var created = db.Groups.First(g => g.Name == "NewCreatedGroup");
            Assert.Equal(user.Id, created.UserOwnerId);
        }

        [Fact]
        public async Task CreateGroup_Forbid_When_UserHasNoPermission()
        {
            using var db = CreateInMemoryDb();

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "uc2", Name = "UC2", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.CreateGroup("ShouldNotCreate");

            Assert.False(db.Groups.Any(g => g.Name == "ShouldNotCreate"));
        }

        [Fact]
        public async Task ArchiveGroup_Archives_When_UserHasManageGroup()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "ToArchive", Roles = new List<GroupRole>() };
            db.Groups.Add(group);

            var groupRole = new GroupRole { Id = Guid.NewGuid(), Name = "GR_Admin", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            groupRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageGroup));
            groupRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.DeleteGroup));
            group.Roles.Add(groupRole);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "ua2", Name = "UA2", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { groupRole } };
            groupRole.RoleUserMembers.Add(user);

            db.GroupRoles.Add(groupRole);
            db.UserEntities.Add(user);

            group.UserOwnerId = user.Id;

            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.ArchiveGroup(group.Id);

            var reloaded = db.Groups.Find(group.Id);
            Assert.True(reloaded.IsArchived);
        }

        [Fact]
        public async Task ArchiveGroup_Forbid_When_UserHasNoPermission()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "NoPermArchive", Roles = new List<GroupRole>() };
            db.Groups.Add(group);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "ua3", Name = "UA3", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.ArchiveGroup(group.Id);

            var reloaded = db.Groups.Find(group.Id);
            Assert.False(reloaded.IsArchived);
        }
    }
}

