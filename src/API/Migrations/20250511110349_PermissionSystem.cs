using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace API.Migrations
{
    /// <inheritdoc />
    public partial class PermissionSystem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KeyCloakUserGroups");

            migrationBuilder.DropTable(
                name: "Users");

            migrationBuilder.CreateTable(
                name: "ApplicationRoles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationRoles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationPermissions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Identifier = table.Column<string>(type: "text", nullable: false),
                    OwnerRoleId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationPermissions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationPermissions_ApplicationRoles_OwnerRoleId",
                        column: x => x.OwnerRoleId,
                        principalTable: "ApplicationRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AppRoleGroupEntityJoinTable",
                columns: table => new
                {
                    AppRolesId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleGroupMembersId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppRoleGroupEntityJoinTable", x => new { x.AppRolesId, x.RoleGroupMembersId });
                    table.ForeignKey(
                        name: "FK_AppRoleGroupEntityJoinTable_ApplicationRoles_AppRolesId",
                        column: x => x.AppRolesId,
                        principalTable: "ApplicationRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AppRoleUserEntityJoinTable",
                columns: table => new
                {
                    AppRolesId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleUserMembersId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppRoleUserEntityJoinTable", x => new { x.AppRolesId, x.RoleUserMembersId });
                    table.ForeignKey(
                        name: "FK_AppRoleUserEntityJoinTable_ApplicationRoles_AppRolesId",
                        column: x => x.AppRolesId,
                        principalTable: "ApplicationRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GroupEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthProviderUserId = table.Column<string>(type: "text", nullable: false),
                    AuthProvider = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupEntities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GroupEntityUserEntityJoinTable",
                columns: table => new
                {
                    MemberOfGroupEntitiesId = table.Column<Guid>(type: "uuid", nullable: false),
                    MembersId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupEntityUserEntityJoinTable", x => new { x.MemberOfGroupEntitiesId, x.MembersId });
                    table.ForeignKey(
                        name: "FK_GroupEntityUserEntityJoinTable_GroupEntities_MemberOfGroupE~",
                        column: x => x.MemberOfGroupEntitiesId,
                        principalTable: "GroupEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GroupPermissions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Identifier = table.Column<string>(type: "text", nullable: false),
                    OwnerRoleId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupPermissions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GroupRoleGroupEntityJoinTable",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupRolesId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleGroupMembersId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupRoleGroupEntityJoinTable", x => new { x.EntityId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_GroupRoleGroupEntityJoinTable_GroupEntities_EntityId",
                        column: x => x.EntityId,
                        principalTable: "GroupEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GroupRoleGroupEntityJoinTable_GroupEntities_RoleGroupMember~",
                        column: x => x.RoleGroupMembersId,
                        principalTable: "GroupEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GroupRoles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupRoles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GroupRoleUserEntityJoinTable",
                columns: table => new
                {
                    EntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupRolesId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleUserMembersId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupRoleUserEntityJoinTable", x => new { x.EntityId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_GroupRoleUserEntityJoinTable_GroupRoles_GroupRolesId",
                        column: x => x.GroupRolesId,
                        principalTable: "GroupRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GroupRoleUserEntityJoinTable_GroupRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "GroupRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Groups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    GroupOwnerId = table.Column<Guid>(type: "uuid", nullable: true),
                    UserOwnerId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Groups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Groups_GroupEntities_GroupOwnerId",
                        column: x => x.GroupOwnerId,
                        principalTable: "GroupEntities",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "UserEntities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "text", nullable: true),
                    FirstName = table.Column<string>(type: "text", nullable: true),
                    LastName = table.Column<string>(type: "text", nullable: true),
                    AuthProviderUserId = table.Column<string>(type: "text", nullable: false),
                    AuthProvider = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserEntities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserEntities_Groups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "Groups",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationPermissions_Id",
                table: "ApplicationPermissions",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationPermissions_OwnerRoleId",
                table: "ApplicationPermissions",
                column: "OwnerRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationRoles_Id",
                table: "ApplicationRoles",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppRoleGroupEntityJoinTable_RoleGroupMembersId",
                table: "AppRoleGroupEntityJoinTable",
                column: "RoleGroupMembersId");

            migrationBuilder.CreateIndex(
                name: "IX_AppRoleUserEntityJoinTable_RoleUserMembersId",
                table: "AppRoleUserEntityJoinTable",
                column: "RoleUserMembersId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupEntities_GroupId",
                table: "GroupEntities",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupEntities_Id",
                table: "GroupEntities",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GroupEntityUserEntityJoinTable_MembersId",
                table: "GroupEntityUserEntityJoinTable",
                column: "MembersId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupPermissions_Id",
                table: "GroupPermissions",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GroupPermissions_OwnerRoleId",
                table: "GroupPermissions",
                column: "OwnerRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoleGroupEntityJoinTable_GroupRolesId",
                table: "GroupRoleGroupEntityJoinTable",
                column: "GroupRolesId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoleGroupEntityJoinTable_RoleGroupMembersId",
                table: "GroupRoleGroupEntityJoinTable",
                column: "RoleGroupMembersId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoleGroupEntityJoinTable_RoleId",
                table: "GroupRoleGroupEntityJoinTable",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoles_GroupId",
                table: "GroupRoles",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoles_Id",
                table: "GroupRoles",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoleUserEntityJoinTable_GroupRolesId",
                table: "GroupRoleUserEntityJoinTable",
                column: "GroupRolesId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoleUserEntityJoinTable_RoleId",
                table: "GroupRoleUserEntityJoinTable",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoleUserEntityJoinTable_RoleUserMembersId",
                table: "GroupRoleUserEntityJoinTable",
                column: "RoleUserMembersId");

            migrationBuilder.CreateIndex(
                name: "IX_Groups_GroupOwnerId",
                table: "Groups",
                column: "GroupOwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_Groups_Id",
                table: "Groups",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Groups_UserOwnerId",
                table: "Groups",
                column: "UserOwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_UserEntities_GroupId",
                table: "UserEntities",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_UserEntities_Id",
                table: "UserEntities",
                column: "Id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AppRoleGroupEntityJoinTable_GroupEntities_RoleGroupMembersId",
                table: "AppRoleGroupEntityJoinTable",
                column: "RoleGroupMembersId",
                principalTable: "GroupEntities",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_AppRoleUserEntityJoinTable_UserEntities_RoleUserMembersId",
                table: "AppRoleUserEntityJoinTable",
                column: "RoleUserMembersId",
                principalTable: "UserEntities",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_GroupEntities_Groups_GroupId",
                table: "GroupEntities",
                column: "GroupId",
                principalTable: "Groups",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_GroupEntityUserEntityJoinTable_UserEntities_MembersId",
                table: "GroupEntityUserEntityJoinTable",
                column: "MembersId",
                principalTable: "UserEntities",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_GroupPermissions_GroupRoles_OwnerRoleId",
                table: "GroupPermissions",
                column: "OwnerRoleId",
                principalTable: "GroupRoles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_GroupRoleGroupEntityJoinTable_GroupRoles_GroupRolesId",
                table: "GroupRoleGroupEntityJoinTable",
                column: "GroupRolesId",
                principalTable: "GroupRoles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_GroupRoleGroupEntityJoinTable_GroupRoles_RoleId",
                table: "GroupRoleGroupEntityJoinTable",
                column: "RoleId",
                principalTable: "GroupRoles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_GroupRoles_Groups_GroupId",
                table: "GroupRoles",
                column: "GroupId",
                principalTable: "Groups",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_GroupRoleUserEntityJoinTable_UserEntities_EntityId",
                table: "GroupRoleUserEntityJoinTable",
                column: "EntityId",
                principalTable: "UserEntities",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_GroupRoleUserEntityJoinTable_UserEntities_RoleUserMembersId",
                table: "GroupRoleUserEntityJoinTable",
                column: "RoleUserMembersId",
                principalTable: "UserEntities",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Groups_UserEntities_UserOwnerId",
                table: "Groups",
                column: "UserOwnerId",
                principalTable: "UserEntities",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Groups_GroupEntities_GroupOwnerId",
                table: "Groups");

            migrationBuilder.DropForeignKey(
                name: "FK_Groups_UserEntities_UserOwnerId",
                table: "Groups");

            migrationBuilder.DropTable(
                name: "ApplicationPermissions");

            migrationBuilder.DropTable(
                name: "AppRoleGroupEntityJoinTable");

            migrationBuilder.DropTable(
                name: "AppRoleUserEntityJoinTable");

            migrationBuilder.DropTable(
                name: "GroupEntityUserEntityJoinTable");

            migrationBuilder.DropTable(
                name: "GroupPermissions");

            migrationBuilder.DropTable(
                name: "GroupRoleGroupEntityJoinTable");

            migrationBuilder.DropTable(
                name: "GroupRoleUserEntityJoinTable");

            migrationBuilder.DropTable(
                name: "ApplicationRoles");

            migrationBuilder.DropTable(
                name: "GroupRoles");

            migrationBuilder.DropTable(
                name: "GroupEntities");

            migrationBuilder.DropTable(
                name: "UserEntities");

            migrationBuilder.DropTable(
                name: "Groups");

            migrationBuilder.CreateTable(
                name: "Users",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    Email = table.Column<string>(type: "text", nullable: false),
                    FirstName = table.Column<string>(type: "text", nullable: false),
                    GroupRoles = table.Column<List<string>>(type: "text[]", nullable: true),
                    LastName = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Users", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "KeyCloakUserGroups",
                columns: table => new
                {
                    UserGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    KeyCloakId = table.Column<string>(type: "text", nullable: true),
                    Name = table.Column<string>(type: "text", nullable: true),
                    ParentId = table.Column<string>(type: "text", nullable: true),
                    Path = table.Column<string>(type: "text", nullable: true),
                    UserId = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KeyCloakUserGroups", x => x.UserGroupId);
                    table.ForeignKey(
                        name: "FK_KeyCloakUserGroups_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_KeyCloakUserGroups_UserId",
                table: "KeyCloakUserGroups",
                column: "UserId");
        }
    }
}
