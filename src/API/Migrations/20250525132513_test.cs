using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace API.Migrations
{
    /// <inheritdoc />
    public partial class test : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_GroupRoleGroupEntityJoinTable_GroupEntities_RoleGroupMember~",
                table: "GroupRoleGroupEntityJoinTable");

            migrationBuilder.DropForeignKey(
                name: "FK_GroupRoleGroupEntityJoinTable_GroupRoles_GroupRolesId",
                table: "GroupRoleGroupEntityJoinTable");

            migrationBuilder.DropForeignKey(
                name: "FK_GroupRoleUserEntityJoinTable_GroupRoles_GroupRolesId",
                table: "GroupRoleUserEntityJoinTable");

            migrationBuilder.DropForeignKey(
                name: "FK_GroupRoleUserEntityJoinTable_UserEntities_RoleUserMembersId",
                table: "GroupRoleUserEntityJoinTable");

            migrationBuilder.DropIndex(
                name: "IX_GroupRoleUserEntityJoinTable_GroupRolesId",
                table: "GroupRoleUserEntityJoinTable");

            migrationBuilder.DropIndex(
                name: "IX_GroupRoleUserEntityJoinTable_RoleUserMembersId",
                table: "GroupRoleUserEntityJoinTable");

            migrationBuilder.DropIndex(
                name: "IX_GroupRoleGroupEntityJoinTable_GroupRolesId",
                table: "GroupRoleGroupEntityJoinTable");

            migrationBuilder.DropIndex(
                name: "IX_GroupRoleGroupEntityJoinTable_RoleGroupMembersId",
                table: "GroupRoleGroupEntityJoinTable");

            migrationBuilder.DropColumn(
                name: "GroupRolesId",
                table: "GroupRoleUserEntityJoinTable");

            migrationBuilder.DropColumn(
                name: "RoleUserMembersId",
                table: "GroupRoleUserEntityJoinTable");

            migrationBuilder.DropColumn(
                name: "GroupRolesId",
                table: "GroupRoleGroupEntityJoinTable");

            migrationBuilder.DropColumn(
                name: "RoleGroupMembersId",
                table: "GroupRoleGroupEntityJoinTable");

            migrationBuilder.AddColumn<Guid>(
                name: "GroupEntityId",
                table: "GroupRoleUserEntityJoinTable",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UserEntityId",
                table: "GroupRoleGroupEntityJoinTable",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GroupEntityId",
                table: "AppRoleUserEntityJoinTable",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoleUserEntityJoinTable_GroupEntityId",
                table: "GroupRoleUserEntityJoinTable",
                column: "GroupEntityId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoleGroupEntityJoinTable_UserEntityId",
                table: "GroupRoleGroupEntityJoinTable",
                column: "UserEntityId");

            migrationBuilder.CreateIndex(
                name: "IX_AppRoleUserEntityJoinTable_GroupEntityId",
                table: "AppRoleUserEntityJoinTable",
                column: "GroupEntityId");

            migrationBuilder.AddForeignKey(
                name: "FK_AppRoleUserEntityJoinTable_GroupEntities_GroupEntityId",
                table: "AppRoleUserEntityJoinTable",
                column: "GroupEntityId",
                principalTable: "GroupEntities",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_GroupRoleGroupEntityJoinTable_UserEntities_UserEntityId",
                table: "GroupRoleGroupEntityJoinTable",
                column: "UserEntityId",
                principalTable: "UserEntities",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_GroupRoleUserEntityJoinTable_GroupEntities_GroupEntityId",
                table: "GroupRoleUserEntityJoinTable",
                column: "GroupEntityId",
                principalTable: "GroupEntities",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AppRoleUserEntityJoinTable_GroupEntities_GroupEntityId",
                table: "AppRoleUserEntityJoinTable");

            migrationBuilder.DropForeignKey(
                name: "FK_GroupRoleGroupEntityJoinTable_UserEntities_UserEntityId",
                table: "GroupRoleGroupEntityJoinTable");

            migrationBuilder.DropForeignKey(
                name: "FK_GroupRoleUserEntityJoinTable_GroupEntities_GroupEntityId",
                table: "GroupRoleUserEntityJoinTable");

            migrationBuilder.DropIndex(
                name: "IX_GroupRoleUserEntityJoinTable_GroupEntityId",
                table: "GroupRoleUserEntityJoinTable");

            migrationBuilder.DropIndex(
                name: "IX_GroupRoleGroupEntityJoinTable_UserEntityId",
                table: "GroupRoleGroupEntityJoinTable");

            migrationBuilder.DropIndex(
                name: "IX_AppRoleUserEntityJoinTable_GroupEntityId",
                table: "AppRoleUserEntityJoinTable");

            migrationBuilder.DropColumn(
                name: "GroupEntityId",
                table: "GroupRoleUserEntityJoinTable");

            migrationBuilder.DropColumn(
                name: "UserEntityId",
                table: "GroupRoleGroupEntityJoinTable");

            migrationBuilder.DropColumn(
                name: "GroupEntityId",
                table: "AppRoleUserEntityJoinTable");

            migrationBuilder.AddColumn<Guid>(
                name: "GroupRolesId",
                table: "GroupRoleUserEntityJoinTable",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "RoleUserMembersId",
                table: "GroupRoleUserEntityJoinTable",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "GroupRolesId",
                table: "GroupRoleGroupEntityJoinTable",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "RoleGroupMembersId",
                table: "GroupRoleGroupEntityJoinTable",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoleUserEntityJoinTable_GroupRolesId",
                table: "GroupRoleUserEntityJoinTable",
                column: "GroupRolesId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoleUserEntityJoinTable_RoleUserMembersId",
                table: "GroupRoleUserEntityJoinTable",
                column: "RoleUserMembersId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoleGroupEntityJoinTable_GroupRolesId",
                table: "GroupRoleGroupEntityJoinTable",
                column: "GroupRolesId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupRoleGroupEntityJoinTable_RoleGroupMembersId",
                table: "GroupRoleGroupEntityJoinTable",
                column: "RoleGroupMembersId");

            migrationBuilder.AddForeignKey(
                name: "FK_GroupRoleGroupEntityJoinTable_GroupEntities_RoleGroupMember~",
                table: "GroupRoleGroupEntityJoinTable",
                column: "RoleGroupMembersId",
                principalTable: "GroupEntities",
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
                name: "FK_GroupRoleUserEntityJoinTable_GroupRoles_GroupRolesId",
                table: "GroupRoleUserEntityJoinTable",
                column: "GroupRolesId",
                principalTable: "GroupRoles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_GroupRoleUserEntityJoinTable_UserEntities_RoleUserMembersId",
                table: "GroupRoleUserEntityJoinTable",
                column: "RoleUserMembersId",
                principalTable: "UserEntities",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
