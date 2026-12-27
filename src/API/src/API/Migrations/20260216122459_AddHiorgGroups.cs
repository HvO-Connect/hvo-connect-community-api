using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace API.src.API.Migrations
{
    /// <inheritdoc />
    public partial class AddHiorgGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HiorgGroupNames",
                table: "UserEntities",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "HiorgGroupVisibilities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    CannotSeeOtherGroups = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HiorgGroupVisibilities", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HiorgGroupVisibilities_Id",
                table: "HiorgGroupVisibilities",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HiorgGroupVisibilities_Name",
                table: "HiorgGroupVisibilities",
                column: "Name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HiorgGroupVisibilities");

            migrationBuilder.DropColumn(
                name: "HiorgGroupNames",
                table: "UserEntities");
        }
    }
}
