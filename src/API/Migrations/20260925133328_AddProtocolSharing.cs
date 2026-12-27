using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace API.Migrations
{
    /// <inheritdoc />
    public partial class AddProtocolSharing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProtocolShares",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ShortId = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ProtocolId = table.Column<string>(type: "text", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    MaxDownloads = table.Column<int>(type: "integer", nullable: false),
                    DownloadCount = table.Column<int>(type: "integer", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Salt = table.Column<byte[]>(type: "bytea", nullable: false),
                    Pbkdf2Iterations = table.Column<int>(type: "integer", nullable: false),
                    VerifierHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    ObjectKey = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProtocolShares", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ShareAccessLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ShortId = table.Column<string>(type: "text", nullable: false),
                    ShareId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Outcome = table.Column<int>(type: "integer", nullable: false),
                    IpHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UserAgent = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShareAccessLogs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProtocolShares_ExpiresAt",
                table: "ProtocolShares",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_ProtocolShares_ProtocolId",
                table: "ProtocolShares",
                column: "ProtocolId");

            migrationBuilder.CreateIndex(
                name: "IX_ProtocolShares_ShortId",
                table: "ProtocolShares",
                column: "ShortId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShareAccessLogs_OccurredAt",
                table: "ShareAccessLogs",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_ShareAccessLogs_ShortId",
                table: "ShareAccessLogs",
                column: "ShortId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProtocolShares");

            migrationBuilder.DropTable(
                name: "ShareAccessLogs");
        }
    }
}
