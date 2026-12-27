using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace API.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleAndTripLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Vehicles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    Fahrzeugkennung = table.Column<string>(type: "text", nullable: false),
                    Kennzeichen = table.Column<string>(type: "text", nullable: false),
                    ResponsibleUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    InitialOdometerKm = table.Column<int>(type: "integer", nullable: true),
                    CurrentOdometerKm = table.Column<int>(type: "integer", nullable: true),
                    NextMonthEndCheckDueDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastMonthEndCheckAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastMonthEndCheckByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsAvailable = table.Column<bool>(type: "boolean", nullable: false),
                    UnavailableReason = table.Column<string>(type: "text", nullable: true),
                    UnavailableSince = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsArchived = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Vehicles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Vehicles_Groups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "Groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Vehicles_UserEntities_LastMonthEndCheckByUserId",
                        column: x => x.LastMonthEndCheckByUserId,
                        principalTable: "UserEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Vehicles_UserEntities_ResponsibleUserId",
                        column: x => x.ResponsibleUserId,
                        principalTable: "UserEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "VehicleMonthEndCheckEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VehicleId = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProtocolId = table.Column<string>(type: "text", nullable: false),
                    TemplateId = table.Column<string>(type: "text", nullable: false),
                    ElementId = table.Column<string>(type: "text", nullable: false),
                    CheckedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PeriodYear = table.Column<int>(type: "integer", nullable: false),
                    PeriodMonth = table.Column<int>(type: "integer", nullable: false),
                    Remarks = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VehicleMonthEndCheckEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VehicleMonthEndCheckEntries_Groups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "Groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VehicleMonthEndCheckEntries_UserEntities_CheckedByUserId",
                        column: x => x.CheckedByUserId,
                        principalTable: "UserEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VehicleMonthEndCheckEntries_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VehicleTripEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VehicleId = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProtocolId = table.Column<string>(type: "text", nullable: false),
                    TemplateId = table.Column<string>(type: "text", nullable: false),
                    ElementId = table.Column<string>(type: "text", nullable: false),
                    DriverUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CoDriverUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UsageStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UsageEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Purpose = table.Column<string>(type: "text", nullable: false),
                    StartKm = table.Column<int>(type: "integer", nullable: false),
                    EndKm = table.Column<int>(type: "integer", nullable: false),
                    DrivenKm = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VehicleTripEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VehicleTripEntries_Groups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "Groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VehicleTripEntries_UserEntities_CoDriverUserId",
                        column: x => x.CoDriverUserId,
                        principalTable: "UserEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_VehicleTripEntries_UserEntities_DriverUserId",
                        column: x => x.DriverUserId,
                        principalTable: "UserEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VehicleTripEntries_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleMonthEndCheckEntries_CheckedByUserId",
                table: "VehicleMonthEndCheckEntries",
                column: "CheckedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VehicleMonthEndCheckEntries_GroupId_PeriodYear_PeriodMonth",
                table: "VehicleMonthEndCheckEntries",
                columns: new[] { "GroupId", "PeriodYear", "PeriodMonth" });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleMonthEndCheckEntries_Id",
                table: "VehicleMonthEndCheckEntries",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VehicleMonthEndCheckEntries_ProtocolId_ElementId",
                table: "VehicleMonthEndCheckEntries",
                columns: new[] { "ProtocolId", "ElementId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VehicleMonthEndCheckEntries_VehicleId_PeriodYear_PeriodMonth",
                table: "VehicleMonthEndCheckEntries",
                columns: new[] { "VehicleId", "PeriodYear", "PeriodMonth" });

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_GroupId",
                table: "Vehicles",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_GroupId_IsArchived",
                table: "Vehicles",
                columns: new[] { "GroupId", "IsArchived" });

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_Id",
                table: "Vehicles",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_LastMonthEndCheckByUserId",
                table: "Vehicles",
                column: "LastMonthEndCheckByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_ResponsibleUserId",
                table: "Vehicles",
                column: "ResponsibleUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VehicleTripEntries_CoDriverUserId",
                table: "VehicleTripEntries",
                column: "CoDriverUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VehicleTripEntries_DriverUserId",
                table: "VehicleTripEntries",
                column: "DriverUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VehicleTripEntries_GroupId_UsageStart",
                table: "VehicleTripEntries",
                columns: new[] { "GroupId", "UsageStart" });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleTripEntries_Id",
                table: "VehicleTripEntries",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VehicleTripEntries_ProtocolId_ElementId",
                table: "VehicleTripEntries",
                columns: new[] { "ProtocolId", "ElementId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VehicleTripEntries_VehicleId_UsageStart",
                table: "VehicleTripEntries",
                columns: new[] { "VehicleId", "UsageStart" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VehicleMonthEndCheckEntries");

            migrationBuilder.DropTable(
                name: "VehicleTripEntries");

            migrationBuilder.DropTable(
                name: "Vehicles");
        }
    }
}
