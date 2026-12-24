using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddReceiptScanAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "receiptscanattempts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    MemberId = table.Column<int>(type: "integer", nullable: true),
                    StoreId = table.Column<int>(type: "integer", nullable: true),
                    Provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ReasonCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EventTimeUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IngestedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ScanSource = table.Column<int>(type: "integer", nullable: false),
                    ReceiptId = table.Column<string>(type: "text", nullable: true),
                    RawQrPayload = table.Column<string>(type: "text", nullable: true),
                    RawMemberIdentifier = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_receiptscanattempts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_receiptscanattempts_CompanyId_IngestedAtUtc",
                table: "receiptscanattempts",
                columns: new[] { "CompanyId", "IngestedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_receiptscanattempts_MemberId",
                table: "receiptscanattempts",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "IX_receiptscanattempts_ReasonCode_IngestedAtUtc",
                table: "receiptscanattempts",
                columns: new[] { "ReasonCode", "IngestedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "receiptscanattempts");
        }
    }
}
