using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddCampaignAttribution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CampaignId",
                table: "membertransactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ControlPercent",
                table: "campaigns",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PointsRuleId",
                table: "campaigns",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "campaignresults",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CampaignId = table.Column<int>(type: "integer", nullable: false),
                    ComputedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    WindowStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    WindowEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SentCount = table.Column<int>(type: "integer", nullable: false),
                    ControlCount = table.Column<int>(type: "integer", nullable: false),
                    TreatmentConverted = table.Column<int>(type: "integer", nullable: false),
                    ControlConverted = table.Column<int>(type: "integer", nullable: false),
                    TreatmentRate = table.Column<double>(type: "double precision", nullable: false),
                    ControlRate = table.Column<double>(type: "double precision", nullable: false),
                    IncrementalConversions = table.Column<double>(type: "double precision", nullable: false),
                    IncrementalRevenue = table.Column<double>(type: "double precision", nullable: false),
                    PointsCost = table.Column<int>(type: "integer", nullable: false),
                    PointsCostEuro = table.Column<double>(type: "double precision", nullable: false),
                    NetValue = table.Column<double>(type: "double precision", nullable: false),
                    IsSignificant = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaignresults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_campaignresults_campaigns_CampaignId",
                        column: x => x.CampaignId,
                        principalTable: "campaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_membertransactions_CampaignId",
                table: "membertransactions",
                column: "CampaignId");

            migrationBuilder.CreateIndex(
                name: "IX_campaigns_PointsRuleId",
                table: "campaigns",
                column: "PointsRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_campaignresults_CampaignId",
                table: "campaignresults",
                column: "CampaignId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_campaigns_pointsrules_PointsRuleId",
                table: "campaigns",
                column: "PointsRuleId",
                principalTable: "pointsrules",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_membertransactions_campaigns_CampaignId",
                table: "membertransactions",
                column: "CampaignId",
                principalTable: "campaigns",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_campaigns_pointsrules_PointsRuleId",
                table: "campaigns");

            migrationBuilder.DropForeignKey(
                name: "FK_membertransactions_campaigns_CampaignId",
                table: "membertransactions");

            migrationBuilder.DropTable(
                name: "campaignresults");

            migrationBuilder.DropIndex(
                name: "IX_membertransactions_CampaignId",
                table: "membertransactions");

            migrationBuilder.DropIndex(
                name: "IX_campaigns_PointsRuleId",
                table: "campaigns");

            migrationBuilder.DropColumn(
                name: "CampaignId",
                table: "membertransactions");

            migrationBuilder.DropColumn(
                name: "ControlPercent",
                table: "campaigns");

            migrationBuilder.DropColumn(
                name: "PointsRuleId",
                table: "campaigns");
        }
    }
}
