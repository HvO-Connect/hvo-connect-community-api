using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace API.Migrations
{
    /// <inheritdoc />
    public partial class AdjustVehicleTripDriverFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_VehicleTripEntries_UserEntities_DriverUserId",
                table: "VehicleTripEntries");

            migrationBuilder.AlterColumn<Guid>(
                name: "DriverUserId",
                table: "VehicleTripEntries",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "CoDriverName",
                table: "VehicleTripEntries",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DriverName",
                table: "VehicleTripEntries",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddForeignKey(
                name: "FK_VehicleTripEntries_UserEntities_DriverUserId",
                table: "VehicleTripEntries",
                column: "DriverUserId",
                principalTable: "UserEntities",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_VehicleTripEntries_UserEntities_DriverUserId",
                table: "VehicleTripEntries");

            migrationBuilder.DropColumn(
                name: "CoDriverName",
                table: "VehicleTripEntries");

            migrationBuilder.DropColumn(
                name: "DriverName",
                table: "VehicleTripEntries");

            migrationBuilder.AlterColumn<Guid>(
                name: "DriverUserId",
                table: "VehicleTripEntries",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_VehicleTripEntries_UserEntities_DriverUserId",
                table: "VehicleTripEntries",
                column: "DriverUserId",
                principalTable: "UserEntities",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
