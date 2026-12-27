using System;
using System.Linq;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using API.Controllers;
using API.Controllers.RequestTypes;
using API.Data;
using HVO.Domain.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using API.Data.Mappers.GroupMapperDTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace API.Tests.GroupTests
{
    public class UnitTestGroupEndpoints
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
        public async Task AddMultipleUsers_Adds_User_To_Role()
        {
            using var db = CreateInMemoryDb();

                var group = new Group { Id = Guid.NewGuid(), Name = "G1", Roles = new List<GroupRole>() };
                var targetRole = new GroupRole { Id = Guid.NewGuid(), Name = "R_tgt", Group = group, GroupId = group.Id, RoleUserMembers = new List<UserEntity>(), Permissions = new List<GroupPermission>() };
                group.Roles.Add(targetRole);

                var adminRole = new GroupRole { Id = Guid.NewGuid(), Name = "R_admin", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
                adminRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageGroup));
                group.Roles.Add(adminRole);

                var adminUser = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "admin", Name = "Admin", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { adminRole } };
                adminRole.RoleUserMembers.Add(adminUser);

                var toAdd = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "add", Name = "AddMe", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };

                group.UserOwnerId = adminUser.Id;

                db.Groups.Add(group);
                db.GroupRoles.AddRange(targetRole, adminRole);
                db.UserEntities.AddRange(adminUser, toAdd);
                db.SaveChanges();

                var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
                controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
                var httpContext = new DefaultHttpContext();
                httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, adminUser.Id.ToString()) }));
                controller.ControllerContext.HttpContext = httpContext;

                var res = await controller.AddMultipleUsers(group.Id, new List<Guid> { toAdd.Id }, targetRole.Id);

                var refreshed = db.GroupRoles.Include(r => r.RoleUserMembers).First(r => r.Id == targetRole.Id);
                Assert.Contains(refreshed.RoleUserMembers, u => u.Id == toAdd.Id);
        }

        [Fact]
        public async Task RemoveMultipleUsers_Removes_User_From_Role()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "G2", Roles = new List<GroupRole>() };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "R", Group = group, GroupId = group.Id, RoleUserMembers = new List<UserEntity>(), Permissions = new List<GroupPermission>() };
            group.Roles.Add(role);

            var adminRole = new GroupRole { Id = Guid.NewGuid(), Name = "R_admin", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            adminRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageGroup));
            group.Roles.Add(adminRole);

            var adminUser = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "admin2", Name = "Admin2", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { adminRole } };
            adminRole.RoleUserMembers.Add(adminUser);

            var member = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "m", Name = "Member", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            role.RoleUserMembers.Add(member);

            group.UserOwnerId = adminUser.Id;

            db.Groups.Add(group);
            db.GroupRoles.AddRange(role, adminRole);
            db.UserEntities.AddRange(adminUser, member);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, adminUser.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.RemoveMultipleUsers(group.Id, new List<Guid> { member.Id }, role.Id);

            var refreshed = db.GroupRoles.Include(r => r.RoleUserMembers).First(r => r.Id == role.Id);
            Assert.DoesNotContain(refreshed.RoleUserMembers, u => u.Id == member.Id);
        }

        [Fact]
        public async Task CreateMultipleGroupRoles_Creates_New_Roles()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "G3", Roles = new List<GroupRole>() };
            var adminRole = new GroupRole { Id = Guid.NewGuid(), Name = "R_admin", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            adminRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageGroup));
            group.Roles.Add(adminRole);

            var adminUser = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "admin3", Name = "Admin3", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { adminRole } };
            adminRole.RoleUserMembers.Add(adminUser);

            group.UserOwnerId = adminUser.Id;

            db.Groups.Add(group);
            db.GroupRoles.Add(adminRole);
            db.UserEntities.Add(adminUser);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, adminUser.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var models = new List<CreateRoleModel> { new CreateRoleModel("NewRole", new[] { PermissionIdentifiers.EditHierarchy }) };
            var res = await controller.CreateMultipleGroupRoles(group.Id, models);

            Assert.True(db.GroupRoles.Any(r => r.Name == "NewRole"));
            var created = db.GroupRoles.Include(r => r.Permissions).First(r => r.Name == "NewRole");
            Assert.Contains(created.Permissions, p => p.Identifier == PermissionIdentifiers.EditHierarchy);
        }

        [Fact]
        public async Task UpdateMultipleGroupRoles_Updates_Role()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "G4", Roles = new List<GroupRole>() };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "OldName", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            role.Permissions.Add(new GroupPermission(PermissionIdentifiers.ReadTemplates));
            group.Roles.Add(role);

            var adminRole = new GroupRole { Id = Guid.NewGuid(), Name = "R_admin", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            adminRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageGroup));
            group.Roles.Add(adminRole);

            var adminUser = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "admin4", Name = "Admin4", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { adminRole } };
            adminRole.RoleUserMembers.Add(adminUser);

            group.UserOwnerId = adminUser.Id;

            db.Groups.Add(group);
            db.GroupRoles.AddRange(role, adminRole);
            db.UserEntities.Add(adminUser);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, adminUser.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var updateModel = new API.Controllers.RequestTypes.UpdateRoleModel(role.Id, "NewName", new[] { PermissionIdentifiers.EditHierarchy });
            var res = await controller.UpdateMultipleGroupRoles(group.Id, new List<API.Controllers.RequestTypes.UpdateRoleModel> { updateModel });

            var refreshed = db.GroupRoles.Include(r => r.Permissions).First(r => r.Id == role.Id);
            Assert.Equal("NewName", refreshed.Name);
            Assert.Contains(refreshed.Permissions, p => p.Identifier == PermissionIdentifiers.EditHierarchy);
        }

        [Fact]
        public async Task DeleteMultipleGroupRoles_Deletes_Role()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "G5", Roles = new List<GroupRole>() };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "ToDelete", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            group.Roles.Add(role);

            var adminRole = new GroupRole { Id = Guid.NewGuid(), Name = "R_admin", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            adminRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.DeleteRole));
            group.Roles.Add(adminRole);

            var adminUser = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "admin5", Name = "Admin5", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { adminRole } };
            adminRole.RoleUserMembers.Add(adminUser);

            group.UserOwnerId = adminUser.Id;

            db.Groups.Add(group);
            db.GroupRoles.AddRange(role, adminRole);
            db.UserEntities.Add(adminUser);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, adminUser.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.DeleteMultipleGroupRoles(group.Id, new List<Guid> { role.Id });

            Assert.False(db.GroupRoles.Any(r => r.Id == role.Id));
        }

        [Fact]
        public async Task GetGroupRoleByID_Returns_Role_When_Authorized()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "G6", Roles = new List<GroupRole>() };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "RoleX", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            group.Roles.Add(role);

            var adminRole = new GroupRole { Id = Guid.NewGuid(), Name = "R_admin", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            adminRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageGroup));
            group.Roles.Add(adminRole);

            var adminUser = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "admin6", Name = "Admin6", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { adminRole } };
            adminRole.RoleUserMembers.Add(adminUser);

            group.UserOwnerId = adminUser.Id;

            db.Groups.Add(group);
            db.GroupRoles.AddRange(role, adminRole);
            db.UserEntities.Add(adminUser);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, adminUser.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.GetGroupRoleByID(group.Id, role.Id);

            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            var valueProp = inner!.GetType().GetProperty("Value");
            var dto = Assert.IsAssignableFrom<object>(valueProp!.GetValue(inner));
            var idProp = dto.GetType().GetProperty("Id");
            Assert.True(idProp != null, "Id property missing on returned DTO");
            Assert.Equal(role.Id, (Guid)idProp!.GetValue(dto));
        }

        [Fact]
        public async Task GetGroupMembers_Returns_Members()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "G7", Roles = new List<GroupRole>() };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "Rmem", Group = group, GroupId = group.Id, RoleUserMembers = new List<UserEntity>(), Permissions = new List<GroupPermission>() };
            group.Roles.Add(role);

            var member = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "m7", Name = "M7", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
            role.RoleUserMembers.Add(member);

            var userQuerying = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "q7", Name = "Q7", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
            role.RoleUserMembers.Add(userQuerying);

            group.UserOwnerId = userQuerying.Id;

            db.Groups.Add(group);
            db.GroupRoles.Add(role);
            db.UserEntities.AddRange(member, userQuerying);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, userQuerying.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.GetGroupMembers(group.Id);

            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            var valueProp = inner!.GetType().GetProperty("Value");
            var collection = Assert.IsAssignableFrom<System.Collections.Generic.IEnumerable<object>>(valueProp!.GetValue(inner));
            Assert.True(collection.Any(item => {
                var idProp = item.GetType().GetProperty("Id");
                return idProp != null && (Guid)idProp.GetValue(item) == member.Id;
            }));
        }

        [Fact]
        public async Task GetGroup_Returns_When_User_Is_Member()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "G_get", Roles = new List<GroupRole>() };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "Rmember", Group = group, GroupId = group.Id, RoleUserMembers = new List<UserEntity>(), Permissions = new List<GroupPermission>() };
            group.Roles.Add(role);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "umember", Name = "UMember", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
            role.RoleUserMembers.Add(user);

            group.UserOwnerId = user.Id;
            db.Groups.Add(group);
            db.GroupRoles.Add(role);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.GetGroup(group.Id);
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            var valueProp = inner!.GetType().GetProperty("Value");
            var dto = Assert.IsAssignableFrom<object>(valueProp!.GetValue(inner));
            var idProp = dto.GetType().GetProperty("Id");
            Assert.True(idProp != null, "Id property missing on returned DTO");
            Assert.Equal(group.Id, (Guid)idProp!.GetValue(dto));
        }

        [Fact]
        public async Task GetGroup_Forbid_When_Not_Authorized()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "G_noaccess", Roles = new List<GroupRole>() };
            group.UserOwnerId = Guid.NewGuid();
            db.Groups.Add(group);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            // Not a member
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "nouser", Name = "NoUser", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.GetGroup(group.Id);
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            Assert.IsType<ForbidHttpResult>(inner);
        }

        [Fact]
        public async Task GetGroup_NotFound_When_Archived()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "G_arch", IsArchived = true, Roles = new List<GroupRole>() };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "R", Group = group, GroupId = group.Id, RoleUserMembers = new List<UserEntity>(), Permissions = new List<GroupPermission>() };
            group.Roles.Add(role);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "uarch", Name = "UArch", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { role } };
            role.RoleUserMembers.Add(user);

            db.Groups.Add(group);
            db.GroupRoles.Add(role);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.GetGroup(group.Id);
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            Assert.IsType<NotFound<string>>(inner);
        }

        [Fact]
        public async Task GetGroupRoles_Returns_When_User_Has_ManageGroup()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "GRoles", Roles = new List<GroupRole>() };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "R1", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            group.Roles.Add(role);

            var adminRole = new GroupRole { Id = Guid.NewGuid(), Name = "R_admin", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            adminRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageGroup));
            group.Roles.Add(adminRole);

            var adminUser = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "admgr", Name = "AdMgr", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { adminRole } };
            adminRole.RoleUserMembers.Add(adminUser);

            db.Groups.Add(group);
            db.GroupRoles.AddRange(role, adminRole);
            db.UserEntities.Add(adminUser);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, adminUser.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.GetGroupRoles(group.Id);
            Assert.True(db.GroupRoles.Any(r => r.GroupId == group.Id && r.Name == "R1"));

            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            Assert.True(inner != null, "inner result is null");
            var valueProp = inner!.GetType().GetProperty("Value");
            Assert.True(valueProp != null, "Value property missing on inner result");
            var rolesReturned = valueProp!.GetValue(inner) as IEnumerable<RoleDTO>;
            Assert.True(rolesReturned != null, "Returned roles collection is null");
            Assert.Contains(rolesReturned!, r => r.Name == "R1");
        }

        [Fact]
        public async Task GetGroupRoles_Forbid_When_No_ManageGroup()
        {
            using var db = CreateInMemoryDb();

            var group = new Group { Id = Guid.NewGuid(), Name = "GR_noadmin", Roles = new List<GroupRole>() };
            db.Groups.Add(group);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "nouser2", Name = "NoAdmin", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.GetGroupRoles(group.Id);
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            Assert.IsType<ForbidHttpResult>(inner);
        }

        [Fact]
        public async Task ListAllGroupsForStatistics_Allows_When_Has_ReadStatistics_AppPermission()
        {
            using var db = CreateInMemoryDb();
            var appRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "StatApp", Permissions = new List<ApplicationPermission> { new ApplicationPermission(PermissionIdentifiers.ReadStatistics) } };
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "ustat", Name = "UStat", OwnedGroups = new List<Group>(), AppRoles = new List<ApplicationRole> { appRole }, GroupRoles = new List<GroupRole>() };
            var g1 = new Group { Id = Guid.NewGuid(), Name = "S1", Roles = new List<GroupRole>() };
            g1.UserOwnerId = user.Id;
            db.Groups.Add(g1);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.ListAllGroupsForStatistics();
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            var valueProp = inner!.GetType().GetProperty("Value");
            var collection = Assert.IsAssignableFrom<System.Collections.Generic.IEnumerable<object>>(valueProp!.GetValue(inner));
            Assert.True(collection.Any(item => {
                var p = item.GetType().GetProperty("Id");
                return p != null && (Guid)p.GetValue(item) == g1.Id;
            }));
        }

        [Fact]
        public async Task ListAllGroupsForHirarchy_Returns_When_User_Has_EditHierarchy()
        {
            using var db = CreateInMemoryDb();

            var p = new Group { Id = Guid.NewGuid(), Name = "H1", Roles = new List<GroupRole>() };
            var c = new Group { Id = Guid.NewGuid(), Name = "H2", Roles = new List<GroupRole>() };
            var link = new GroupParentChildLink { ParentId = p.Id, Parent = p, ChildId = c.Id, Child = c, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };

            var roleP = new GroupRole { Id = Guid.NewGuid(), Name = "Rhp", Group = p, GroupId = p.Id, Permissions = new List<GroupPermission> { new GroupPermission(PermissionIdentifiers.EditHierarchy) } };
            p.Roles.Add(roleP);
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "uh", Name = "UH", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { roleP } };
            roleP.RoleUserMembers.Add(user);

            db.Groups.AddRange(p, c);
            db.GroupParentChildLinks.Add(link);
            db.GroupRoles.Add(roleP);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.ListAllGroupsForHirarchy();
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            var valueProp = inner!.GetType().GetProperty("Value");
            var collection = Assert.IsAssignableFrom<System.Collections.Generic.IEnumerable<object>>(valueProp!.GetValue(inner));
            Assert.True(collection.Any(item => {
                var idProp = item.GetType().GetProperty("Id");
                return idProp != null && (Guid)idProp.GetValue(item) == p.Id;
            }));
        }

        [Fact]
        public async Task ListAllGroupsForHirarchyWithWriteTemplate_Returns_When_User_Has_EditHierarchy()
        {
            using var db = CreateInMemoryDb();

            var p = new Group { Id = Guid.NewGuid(), Name = "HW1", Roles = new List<GroupRole>() };
            var c = new Group { Id = Guid.NewGuid(), Name = "HW2", Roles = new List<GroupRole>() };
            var link = new GroupParentChildLink { ParentId = p.Id, Parent = p, ChildId = c.Id, Child = c, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };

            var roleP = new GroupRole { Id = Guid.NewGuid(), Name = "RhpW", Group = p, GroupId = p.Id, Permissions = new List<GroupPermission> { new GroupPermission(PermissionIdentifiers.EditHierarchy), new GroupPermission(PermissionIdentifiers.WriteTemplates) } };
            p.Roles.Add(roleP);
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "uwh", Name = "UWH", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { roleP } };
            roleP.RoleUserMembers.Add(user);

            db.Groups.AddRange(p, c);
            db.GroupParentChildLinks.Add(link);
            db.GroupRoles.Add(roleP);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.ListAllGroupsForHirarchyWithWriteTemplate();
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            var valueProp = inner!.GetType().GetProperty("Value");
            var collection = Assert.IsAssignableFrom<System.Collections.Generic.IEnumerable<object>>(valueProp!.GetValue(inner));
            Assert.True(collection.Any(item => {
                var idProp = item.GetType().GetProperty("Id");
                return idProp != null && (Guid)idProp.GetValue(item) == p.Id;
            }));
        }

        [Fact]
        public async Task ListAllGroups_Returns_When_User_Has_ManageGroup()
        {
            using var db = CreateInMemoryDb();
            var group = new Group { Id = Guid.NewGuid(), Name = "LA1", Roles = new List<GroupRole>() };
            var adminRole = new GroupRole { Id = Guid.NewGuid(), Name = "R_adminLG", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            adminRole.Permissions.Add(new GroupPermission(PermissionIdentifiers.ManageGroup));
            group.Roles.Add(adminRole);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "ulag", Name = "ULag", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { adminRole } };
            adminRole.RoleUserMembers.Add(user);

            group.UserOwnerId = user.Id;

            db.Groups.Add(group);
            db.GroupRoles.Add(adminRole);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.ListAllGroups();
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            var valueProp = inner!.GetType().GetProperty("Value");
            var collection = Assert.IsAssignableFrom<System.Collections.Generic.IEnumerable<object>>(valueProp!.GetValue(inner));
            Assert.True(collection.Any(item => {
                var p = item.GetType().GetProperty("Id");
                return p != null && (Guid)p.GetValue(item) == group.Id;
            }));
        }

        [Fact]
        public async Task ListAllGroups_Forbid_When_User_Has_No_Permission()
        {
            using var db = CreateInMemoryDb();
            var g = new Group { Id = Guid.NewGuid(), Name = "LA_no", Roles = new List<GroupRole>() };
            db.Groups.Add(g);
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "uno", Name = "Uno", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.ListAllGroups();
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            var valueProp = inner!.GetType().GetProperty("Value");
            var collection = Assert.IsAssignableFrom<System.Collections.Generic.IEnumerable<object>>(valueProp!.GetValue(inner));
            Assert.False(collection.Any());
        }

        [Fact]
        public async Task AddMultipleUsers_Forbid_When_User_Has_No_ManageGroup()
        {
            using var db = CreateInMemoryDb();
            var group = new Group { Id = Guid.NewGuid(), Name = "G_forbid_add", Roles = new List<GroupRole>() };
            var targetRole = new GroupRole { Id = Guid.NewGuid(), Name = "R_tgt", Group = group, GroupId = group.Id, RoleUserMembers = new List<UserEntity>(), Permissions = new List<GroupPermission>() };
            group.Roles.Add(targetRole);

            db.Groups.Add(group);
            db.GroupRoles.Add(targetRole);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "noadmin_add", Name = "NoAdminAdd", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.AddMultipleUsers(group.Id, new List<Guid> { Guid.NewGuid() }, targetRole.Id);
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            Assert.IsType<ForbidHttpResult>(inner);
        }

        [Fact]
        public async Task RemoveMultipleUsers_Forbid_When_User_Has_No_ManageGroup()
        {
            using var db = CreateInMemoryDb();
            var group = new Group { Id = Guid.NewGuid(), Name = "G_forbid_remove", Roles = new List<GroupRole>() };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "R", Group = group, GroupId = group.Id, RoleUserMembers = new List<UserEntity>(), Permissions = new List<GroupPermission>() };
            group.Roles.Add(role);

            db.Groups.Add(group);
            db.GroupRoles.Add(role);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "noadmin_rem", Name = "NoAdminRem", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.RemoveMultipleUsers(group.Id, new List<Guid> { Guid.NewGuid() }, role.Id);
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            Assert.IsType<ForbidHttpResult>(inner);
        }

        [Fact]
        public async Task CreateMultipleGroupRoles_Forbid_When_User_Has_No_ManageGroup()
        {
            using var db = CreateInMemoryDb();
            var group = new Group { Id = Guid.NewGuid(), Name = "G_forbid_create", Roles = new List<GroupRole>() };
            db.Groups.Add(group);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "noadmin_create", Name = "NoAdminCreate", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.CreateMultipleGroupRoles(group.Id, new List<CreateRoleModel> { new CreateRoleModel("X", Array.Empty<string>()) });
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            Assert.IsType<ForbidHttpResult>(inner);
        }

        [Fact]
        public async Task UpdateMultipleGroupRoles_Forbid_When_User_Has_No_ManageGroup()
        {
            using var db = CreateInMemoryDb();
            var group = new Group { Id = Guid.NewGuid(), Name = "G_forbid_update", Roles = new List<GroupRole>() };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "R_upd", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            group.Roles.Add(role);
            db.Groups.Add(group);
            db.GroupRoles.Add(role);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "noadmin_upd", Name = "NoAdminUpd", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var model = new UpdateRoleModel(role.Id, "New", new[] { PermissionIdentifiers.EditHierarchy });
            var res = await controller.UpdateMultipleGroupRoles(group.Id, new List<UpdateRoleModel> { model });
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            Assert.IsType<ForbidHttpResult>(inner);
        }

        [Fact]
        public async Task DeleteMultipleGroupRoles_Forbid_When_User_Has_No_DeleteRole()
        {
            using var db = CreateInMemoryDb();
            var group = new Group { Id = Guid.NewGuid(), Name = "G_forbid_del", Roles = new List<GroupRole>() };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "R_del", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            group.Roles.Add(role);
            db.Groups.Add(group);
            db.GroupRoles.Add(role);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "noadmin_del", Name = "NoAdminDel", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.DeleteMultipleGroupRoles(group.Id, new List<Guid> { role.Id });
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            Assert.IsType<ForbidHttpResult>(inner);
        }

        [Fact]
        public async Task GetGroupRoleByID_Forbid_When_No_ManageGroup()
        {
            using var db = CreateInMemoryDb();
            var group = new Group { Id = Guid.NewGuid(), Name = "G_role_forbid", Roles = new List<GroupRole>() };
            var role = new GroupRole { Id = Guid.NewGuid(), Name = "RoleF", Group = group, GroupId = group.Id, Permissions = new List<GroupPermission>() };
            group.Roles.Add(role);
            db.Groups.Add(group);
            db.GroupRoles.Add(role);

            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "norolemgr", Name = "NoRoleMgr", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.GetGroupRoleByID(group.Id, role.Id);
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            Assert.IsType<ForbidHttpResult>(inner);
        }

        [Fact]
        public async Task GetGroupMembers_Forbid_When_User_Not_Member()
        {
            using var db = CreateInMemoryDb();
            var group = new Group { Id = Guid.NewGuid(), Name = "G_members_forbid", Roles = new List<GroupRole>() };
            db.Groups.Add(group);
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "nomember", Name = "NoMember", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.GetGroupMembers(group.Id);
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            Assert.IsType<ForbidHttpResult>(inner);
        }

        [Fact]
        public async Task ListAllGroupsForStatistics_Empty_When_No_Permission_Or_Membership()
        {
            using var db = CreateInMemoryDb();
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "nostat", Name = "NoStat", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.ListAllGroupsForStatistics();
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            var valueProp = inner!.GetType().GetProperty("Value");
            var collection = Assert.IsAssignableFrom<System.Collections.Generic.IEnumerable<object>>(valueProp!.GetValue(inner));
            Assert.False(collection.Any());
        }

        // Only groups whose protocols the user can see. The parent group is always included.
        [Theory]
        [InlineData(new string[0], false)]
        [InlineData(new[] { PermissionIdentifiers.ReadProtocols }, false)]
        [InlineData(new[] { PermissionIdentifiers.ReadProtocols, PermissionIdentifiers.ReadChildGroupProtocols }, true)]
        [InlineData(new[] { PermissionIdentifiers.ManageChildGroupProtocols }, true)]
        [InlineData(new[] { PermissionIdentifiers.EditHierarchy }, false)]
        public async Task ListGroupNamesForProtocols_ReturnsOnlyGroupsWithVisibleProtocols(string[] parentPermissions, bool expectChild)
        {
            using var db = CreateInMemoryDb();
            var (user, p, c, other) = SeedParentChildAndOtherGroup(db, parentPermissions, childViewTemplateIds: new List<string> { "tpl-1" });

            var names = await CallListGroupNamesForProtocols(db, user);

            Assert.Equal("NP", names[p.Id.ToString()]);
            Assert.Equal(expectChild, names.ContainsKey(c.Id.ToString()));
            Assert.False(names.ContainsKey(other.Id.ToString()));
        }

        // Without a shared template, the subgroup is not visible.
        [Fact]
        public async Task ListGroupNamesForProtocols_ManageChild_WithoutInheritedTemplates_ExcludesChild()
        {
            using var db = CreateInMemoryDb();
            var (user, _, c, _) = SeedParentChildAndOtherGroup(db, new[] { PermissionIdentifiers.ManageChildGroupProtocols }, childViewTemplateIds: new List<string>());

            var names = await CallListGroupNamesForProtocols(db, user);

            Assert.False(names.ContainsKey(c.Id.ToString()));
        }

        private (UserEntity user, Group parent, Group child, Group other) SeedParentChildAndOtherGroup(ApplicationDbContext db, string[] parentPermissions, List<string> childViewTemplateIds)
        {
            var p = new Group { Id = Guid.NewGuid(), Name = "NP", Roles = new List<GroupRole>() };
            var c = new Group { Id = Guid.NewGuid(), Name = "NC", Roles = new List<GroupRole>() };
            var other = new Group { Id = Guid.NewGuid(), Name = "NO", Roles = new List<GroupRole>() };
            var link = new GroupParentChildLink { ParentId = p.Id, Parent = p, ChildId = c.Id, Child = c, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = childViewTemplateIds };

            var roleP = new GroupRole { Id = Guid.NewGuid(), Name = "Rnp", Group = p, GroupId = p.Id, Permissions = parentPermissions.Select(perm => new GroupPermission(perm)).ToList() };
            p.Roles.Add(roleP);
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "unp", Name = "UNP", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { roleP } };
            roleP.RoleUserMembers.Add(user);

            db.Groups.AddRange(p, c, other);
            db.GroupParentChildLinks.Add(link);
            db.GroupRoles.Add(roleP);
            db.UserEntities.Add(user);
            db.SaveChanges();

            return (user, p, c, other);
        }

        private async Task<Dictionary<string, string>> CallListGroupNamesForProtocols(ApplicationDbContext db, UserEntity user)
        {
            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.ListGroupNamesForProtocols(CancellationToken.None);
            var ok = Assert.IsType<Ok<Dictionary<string, string>>>(res.Result);
            return ok.Value!;
        }

        // The same groups as for statistics and export. Being a member is not enough.
        [Theory]
        [InlineData(new string[0], false, false)]
        [InlineData(new[] { PermissionIdentifiers.ReadStatistics }, true, false)]
        [InlineData(new[] { PermissionIdentifiers.ReadStatistics, PermissionIdentifiers.ReadChildGroupStatistics }, true, true)]
        [InlineData(new[] { PermissionIdentifiers.ReadStatistics, PermissionIdentifiers.EditHierarchy }, true, false)]
        public async Task ListAllGroupsForStatistics_GroupPermissions_ReturnsStatisticGroups(string[] parentPermissions, bool expectParent, bool expectChild)
        {
            using var db = CreateInMemoryDb();

            var p = new Group { Id = Guid.NewGuid(), Name = "SP", Roles = new List<GroupRole>() };
            var c = new Group { Id = Guid.NewGuid(), Name = "SC", Roles = new List<GroupRole>() };
            var link = new GroupParentChildLink { ParentId = p.Id, Parent = p, ChildId = c.Id, Child = c, AllowedTemplateIdsToEvaluate = new List<string>(), AllowedTemplateIdsToView = new List<string>() };

            var roleP = new GroupRole { Id = Guid.NewGuid(), Name = "Rsp", Group = p, GroupId = p.Id, Permissions = parentPermissions.Select(perm => new GroupPermission(perm)).ToList() };
            p.Roles.Add(roleP);
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "usp", Name = "USP", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole> { roleP } };
            roleP.RoleUserMembers.Add(user);
            p.UserOwnerId = user.Id;
            c.UserOwnerId = user.Id;

            db.Groups.AddRange(p, c);
            db.GroupParentChildLinks.Add(link);
            db.GroupRoles.Add(roleP);
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.ListAllGroupsForStatistics();
            var ok = Assert.IsType<Ok<IEnumerable<GroupDTO>>>(res.Result);
            var ids = ok.Value!.Select(g => g.Id).ToList();

            Assert.Equal(expectParent, ids.Contains(p.Id));
            Assert.Equal(expectChild, ids.Contains(c.Id));
        }

        [Fact]
        public async Task ListAllGroupsForHirarchy_Empty_When_No_EditHierarchy()
        {
            using var db = CreateInMemoryDb();
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "noedit", Name = "NoEdit", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.ListAllGroupsForHirarchy();
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            var valueProp = inner!.GetType().GetProperty("Value");
            var collection = Assert.IsAssignableFrom<System.Collections.Generic.IEnumerable<object>>(valueProp!.GetValue(inner));
            Assert.False(collection.Any());
        }

        [Fact]
        public async Task ListAllGroupsForHirarchyWithWriteTemplate_Empty_When_No_WriteTemplates()
        {
            using var db = CreateInMemoryDb();
            var user = new UserEntity { Id = Guid.NewGuid(), AuthProvider = "test", AuthProviderUserId = "nowrite", Name = "NoWrite", OwnedGroups = new List<Group>(), AppRoles = Array.Empty<ApplicationRole>(), GroupRoles = new List<GroupRole>() };
            db.UserEntities.Add(user);
            db.SaveChanges();

            var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
            controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
            var httpContext = new DefaultHttpContext();
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
            controller.ControllerContext.HttpContext = httpContext;

            var res = await controller.ListAllGroupsForHirarchyWithWriteTemplate();
            var resultProp = res.GetType().GetProperty("Result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object? inner = null;
            if (resultProp != null)
                inner = resultProp.GetValue(res);
            else
                inner = res.GetType().GetField("<Result>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(res);

            var valueProp = inner!.GetType().GetProperty("Value");
            var collection = Assert.IsAssignableFrom<System.Collections.Generic.IEnumerable<object>>(valueProp!.GetValue(inner));
            Assert.False(collection.Any());
        }
    }
}

