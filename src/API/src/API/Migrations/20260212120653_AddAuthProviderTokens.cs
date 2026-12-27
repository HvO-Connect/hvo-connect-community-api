using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace API.src.API.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthProviderTokens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuthProviderTokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderId = table.Column<string>(type: "text", nullable: false),
                    RefreshToken = table.Column<string>(type: "text", nullable: true),
                    AccessToken = table.Column<string>(type: "text", nullable: true),
                    AccessTokenExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuthProviderTokens", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuthProviderTokens_Id",
                table: "AuthProviderTokens",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuthProviderTokens_ProviderId",
                table: "AuthProviderTokens",
                column: "ProviderId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuthProviderTokens");
        }
    }
}
