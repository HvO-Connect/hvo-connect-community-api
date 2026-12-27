using System;
using System.Collections.Generic;
using System.Linq;
using API.Data;
using HVO.Domain.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;
using Microsoft.Extensions.Logging.Abstractions;
using API.Controllers;
using System.Threading.Tasks;

namespace API.Tests.GroupHandling
{
	public class UnitTestGroupHandling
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
		public void CreateGroup_PersistsGroupRolesAndMembers()
		{
			using var db = CreateInMemoryDb();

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
				GroupRoles = new List<GroupRole>()
			};

			var group = new API.Data.Group
			{
				Id = Guid.NewGuid(),
				Name = "G1",
				Roles = new List<GroupRole>(),
				UserMembers = new List<UserEntity>()
			};

			var role = new GroupRole
			{
				Id = Guid.NewGuid(),
				Name = "MemberRole",
				Group = group,
				GroupId = group.Id,
				Permissions = new List<GroupPermission>(),
				RoleUserMembers = new List<UserEntity>(),
				RoleGroupMembers = new List<GroupEntity>()
			};

			role.RoleUserMembers.Add(user);
			group.Roles.Add(role);

			db.UserEntities.Add(user);
			db.Groups.Add(group);
			db.GroupRoles.Add(role);
			db.SaveChanges();

			var storedGroup = db.Groups
				.Include(g => g.Roles)
					.ThenInclude(r => r.RoleUserMembers)
				.FirstOrDefault(g => g.Id == group.Id);

			Assert.NotNull(storedGroup);
			Assert.Single(storedGroup.Roles);
			Assert.Single(storedGroup.Roles.First().RoleUserMembers);

			var storedUser = db.UserEntities
				.Include(u => u.GroupRoles)
				.First(u => u.Id == user.Id);
			Assert.Contains(storedUser.GroupRoles, gr => gr.Id == role.Id);
		}

		[Fact]
		public void DeleteParent_RemovesParentChildLink_ChildRemains()
		{
			using var db = CreateInMemoryDb();

			var parent = new API.Data.Group { Id = Guid.NewGuid(), Name = "P", Roles = new List<GroupRole>() };
			var child = new API.Data.Group { Id = Guid.NewGuid(), Name = "C", Roles = new List<GroupRole>() };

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

			db.Groups.Add(parent);
			db.Groups.Add(child);
			db.GroupParentChildLinks.Add(link);
			db.SaveChanges();

			db.Groups.Remove(parent);
			db.SaveChanges();

			var remainingChild = db.Groups.Include(g => g.Parents).FirstOrDefault(g => g.Id == child.Id);
			Assert.NotNull(remainingChild);
			Assert.Empty(remainingChild.Parents);
			Assert.Null(db.Groups.Find(parent.Id));
			Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == parent.Id));
		}

		[Fact]
		public void DeleteGroup_RemovesRolesAndMemberships()
		{
			using var db = CreateInMemoryDb();

			var user = new UserEntity
			{
				Id = Guid.NewGuid(),
				AuthProvider = "test",
				AuthProviderUserId = "u2",
				Name = "User Two",
				FirstName = "User",
				LastName = "Two",
				OwnedGroups = new List<Group>(),
				AppRoles = Array.Empty<ApplicationRole>(),
				GroupRoles = new List<GroupRole>()
			};

			var group = new API.Data.Group { Id = Guid.NewGuid(), Name = "GDel", Roles = new List<GroupRole>() };
			var role = new GroupRole
			{
				Id = Guid.NewGuid(),
				Name = "RDel",
				Group = group,
				GroupId = group.Id,
				Permissions = new List<GroupPermission>(),
				RoleUserMembers = new List<UserEntity>(),
				RoleGroupMembers = new List<GroupEntity>()
			};

			role.RoleUserMembers.Add(user);
			group.Roles.Add(role);

			db.UserEntities.Add(user);
			db.Groups.Add(group);
			db.GroupRoles.Add(role);
			db.SaveChanges();

			db.Groups.Remove(group);
			db.SaveChanges();

			Assert.Null(db.Groups.Find(group.Id));
			Assert.False(db.GroupRoles.Any(r => r.Id == role.Id));

			var reloadedUser = db.UserEntities.Include(u => u.GroupRoles).First(u => u.Id == user.Id);
			Assert.DoesNotContain(reloadedUser.GroupRoles, gr => gr.Id == role.Id);
		}

		[Fact]
		public void DeleteMiddle_RemovesLinks_LeavesChildren()
		{
			using var db = CreateInMemoryDb();

			// A is the parent of B, and B is the parent of C.
			var a = new API.Data.Group { Id = Guid.NewGuid(), Name = "A", Roles = new List<GroupRole>() };
			var b = new API.Data.Group { Id = Guid.NewGuid(), Name = "B", Roles = new List<GroupRole>() };
			var c = new API.Data.Group { Id = Guid.NewGuid(), Name = "C", Roles = new List<GroupRole>() };

			var linkAB = new GroupParentChildLink
			{
				ParentId = a.Id,
				Parent = a,
				ChildId = b.Id,
				Child = b,
				AllowedTemplateIdsToView = new List<string>(),
				AllowedTemplateIdsToEvaluate = new List<string>()
			};

			var linkBC = new GroupParentChildLink
			{
				ParentId = b.Id,
				Parent = b,
				ChildId = c.Id,
				Child = c,
				AllowedTemplateIdsToView = new List<string>(),
				AllowedTemplateIdsToEvaluate = new List<string>()
			};

			a.Children = new List<GroupParentChildLink> { linkAB };
			b.Parents = new List<GroupParentChildLink> { linkAB };
			b.Children = new List<GroupParentChildLink> { linkBC };
			c.Parents = new List<GroupParentChildLink> { linkBC };

			db.Groups.AddRange(a, b, c);
			db.GroupParentChildLinks.AddRange(linkAB, linkBC);
			db.SaveChanges();

			db.Groups.Remove(b);
			db.SaveChanges();

			// A and C still exist, but are not connected.
			Assert.NotNull(db.Groups.Find(a.Id));
			Assert.NotNull(db.Groups.Find(c.Id));
			Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == b.Id || l.ChildId == b.Id));
			Assert.False(db.GroupParentChildLinks.Any(l => l.ParentId == a.Id && l.ChildId == c.Id));
		}

		[Fact]
		public async Task ArchiveLeafGroup_AllowsArchiveWhenNoChildren()
		{
			using var db = CreateInMemoryDb();

			var user = new UserEntity
			{
				Id = Guid.NewGuid(),
				AuthProvider = "test",
				AuthProviderUserId = "ua",
				Name = "Archivist",
				OwnedGroups = new List<Group>(),
				AppRoles = Array.Empty<ApplicationRole>(),
				GroupRoles = new List<GroupRole>()
			};

			var appRole = new API.Data.ApplicationRole
			{
				Id = Guid.NewGuid(),
				Name = "AppAdmin",
				Permissions = new List<API.Data.ApplicationPermission>
				{
					new API.Data.ApplicationPermission(PermissionIdentifiers.DeleteGroup),
					new API.Data.ApplicationPermission(PermissionIdentifiers.ManageGroup)
				}
			};

			user.AppRoles = new List<API.Data.ApplicationRole> { appRole };

			db.UserEntities.Add(user);

			var g = new API.Data.Group { Id = Guid.NewGuid(), Name = "Leaf", Roles = new List<GroupRole>() };
			g.Owner = user;
			db.Groups.Add(g);
			db.SaveChanges();

			var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
			controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
			var httpContext = new DefaultHttpContext();
			httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
			controller.ControllerContext.HttpContext = httpContext;

			var res = await controller.ArchiveGroup(g.Id);

			var refreshed = db.Groups.Find(g.Id);
			Assert.NotNull(refreshed);
			Assert.True(refreshed.IsArchived);
		}

		[Fact]
		public async Task ArchiveParentGroup_BlockedWhenHasChildren()
		{
			using var db = CreateInMemoryDb();

			var user = new UserEntity
			{
				Id = Guid.NewGuid(),
				AuthProvider = "test",
				AuthProviderUserId = "ub",
				Name = "Archivist",
				OwnedGroups = new List<Group>(),
				AppRoles = Array.Empty<ApplicationRole>(),
				GroupRoles = new List<GroupRole>()
			};

			var appRole = new API.Data.ApplicationRole
			{
				Id = Guid.NewGuid(),
				Name = "AppAdmin",
				Permissions = new List<API.Data.ApplicationPermission>
				{
					new API.Data.ApplicationPermission(PermissionIdentifiers.DeleteGroup),
					new API.Data.ApplicationPermission(PermissionIdentifiers.ManageGroup)
				}
			};

			user.AppRoles = new List<API.Data.ApplicationRole> { appRole };

			db.UserEntities.Add(user);

			var parent = new API.Data.Group { Id = Guid.NewGuid(), Name = "P", Roles = new List<GroupRole>() };
			var child = new API.Data.Group { Id = Guid.NewGuid(), Name = "C", Roles = new List<GroupRole>() };

			parent.Owner = user;
			child.Owner = user;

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

			db.Groups.AddRange(parent, child);
			db.GroupParentChildLinks.Add(link);
			db.SaveChanges();

			var controller = new GroupController(NullLogger<ProtocolController>.Instance, db, GetTestConfiguration());
			controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext();
			var httpContext = new DefaultHttpContext();
			httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()) }));
			controller.ControllerContext.HttpContext = httpContext;

			var res = await controller.ArchiveGroup(parent.Id);

			// Not archived, because the group has subgroups.
			var refreshed = db.Groups.Find(parent.Id);
			Assert.NotNull(refreshed);
			Assert.False(refreshed.IsArchived);
			Assert.True(db.GroupParentChildLinks.Any(l => l.ParentId == parent.Id));
		}
	}
}


