using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddRedemptionConfirmation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProviderMessageId",
                table: "otprequests",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "redemptionconfirmations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    MemberId = table.Column<int>(type: "integer", nullable: false),
                    RewardTypeId = table.Column<int>(type: "integer", nullable: false),
                    RedemptionId = table.Column<int>(type: "integer", nullable: true),
                    MobileNumber = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    MemberFirstName = table.Column<string>(type: "text", nullable: true),
                    MemberLastName = table.Column<string>(type: "text", nullable: true),
                    PointsBefore = table.Column<int>(type: "integer", nullable: false),
                    PointsAfter = table.Column<int>(type: "integer", nullable: true),
                    SmsSentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ConfirmedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ProviderMessageId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_redemptionconfirmations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_redemptionconfirmations_companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_redemptionconfirmations_members_MemberId",
                        column: x => x.MemberId,
                        principalTable: "members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_redemptionconfirmations_redemptions_RedemptionId",
                        column: x => x.RedemptionId,
                        principalTable: "redemptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_redemptionconfirmations_rewardtypes_RewardTypeId",
                        column: x => x.RewardTypeId,
                        principalTable: "rewardtypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_redemptionconfirmations_CompanyId_MemberId_CreatedAt",
                table: "redemptionconfirmations",
                columns: new[] { "CompanyId", "MemberId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_redemptionconfirmations_MemberId",
                table: "redemptionconfirmations",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "IX_redemptionconfirmations_RedemptionId",
                table: "redemptionconfirmations",
                column: "RedemptionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_redemptionconfirmations_RewardTypeId",
                table: "redemptionconfirmations",
                column: "RewardTypeId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "redemptionconfirmations");

            migrationBuilder.DropColumn(
                name: "ProviderMessageId",
                table: "otprequests");
        }
    }
}
