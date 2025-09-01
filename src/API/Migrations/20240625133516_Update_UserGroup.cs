using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace API.Migrations;

/// <inheritdoc />
public partial class Update_UserGroup : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<List<string>>(
            name: "GroupRoles",
            table: "Users",
            type: "text[]",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "KeyCloakUserGroups",
            columns: table => new
            {
                UserGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                KeyCloakId = table.Column<string>(type: "text", nullable: true),
                Name = table.Column<string>(type: "text", nullable: true),
                Path = table.Column<string>(type: "text", nullable: true),
                ParentId = table.Column<string>(type: "text", nullable: true),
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

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "KeyCloakUserGroups");

        migrationBuilder.DropColumn(
            name: "GroupRoles",
            table: "Users");
    }
}
