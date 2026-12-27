using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace API.src.API.Migrations
{
    /// <inheritdoc />
    public partial class AddHiOrgPermissionsToUserAndAdvancedPermissionsFlagToVisibility : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HiOrgPermissions",
                table: "UserEntities",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "CannotSeeOtherGroupsEvenWithAdvancedPermissions",
                table: "HiorgGroupVisibilities",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HiOrgPermissions",
                table: "UserEntities");

            migrationBuilder.DropColumn(
                name: "CannotSeeOtherGroupsEvenWithAdvancedPermissions",
                table: "HiorgGroupVisibilities");
        }
    }
}
