using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddCampaignEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EvidenceLabel",
                table: "campaignresults",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FinalizedAt",
                table: "campaignresults",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MeasurementVersion",
                table: "campaignresults",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "NetValueEstimate",
                table: "campaignresults",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OutcomeKind",
                table: "campaignresults",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "RateDifferenceHigh",
                table: "campaignresults",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "RateDifferenceLow",
                table: "campaignresults",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SpendDifferenceHigh",
                table: "campaignresults",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SpendDifferenceLow",
                table: "campaignresults",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "campaignresults",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "campaigncouponlinks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CampaignId = table.Column<int>(type: "integer", nullable: false),
                    SpecialOfferCouponId = table.Column<int>(type: "integer", nullable: false),
                    LinkedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaigncouponlinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_campaigncouponlinks_campaigns_CampaignId",
                        column: x => x.CampaignId,
                        principalTable: "campaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_campaigncouponlinks_specialoffercoupons_SpecialOfferCouponId",
                        column: x => x.SpecialOfferCouponId,
                        principalTable: "specialoffercoupons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "campaigngroupmeasures",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CampaignId = table.Column<int>(type: "integer", nullable: false),
                    Group = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AssignedCount = table.Column<int>(type: "integer", nullable: false),
                    DeliveredCount = table.Column<int>(type: "integer", nullable: false),
                    QualifyingPurchases = table.Column<int>(type: "integer", nullable: false),
                    MembersQualified = table.Column<int>(type: "integer", nullable: false),
                    UsedPurchases = table.Column<int>(type: "integer", nullable: false),
                    ExpiredPurchases = table.Column<int>(type: "integer", nullable: false),
                    OpenPurchases = table.Column<int>(type: "integer", nullable: false),
                    LostToOtherPurchases = table.Column<int>(type: "integer", nullable: false),
                    VoidedPurchases = table.Column<int>(type: "integer", nullable: false),
                    MembersUsed = table.Column<int>(type: "integer", nullable: false),
                    CashCollected = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ProductCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    UnknownCostCount = table.Column<int>(type: "integer", nullable: false),
                    OfferCardViewers = table.Column<int>(type: "integer", nullable: false),
                    Visits = table.Column<int>(type: "integer", nullable: false),
                    Spend = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Litres = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    BeforeVisits = table.Column<int>(type: "integer", nullable: false),
                    BeforeSpend = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    BeforeLitres = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    BeforeDays = table.Column<int>(type: "integer", nullable: false),
                    ComputedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaigngroupmeasures", x => x.Id);
                    table.ForeignKey(
                        name: "FK_campaigngroupmeasures_campaigns_CampaignId",
                        column: x => x.CampaignId,
                        principalTable: "campaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "campaignresultsnapshots",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CampaignId = table.Column<int>(type: "integer", nullable: false),
                    ComputedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    MeasurementVersion = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    EvidenceLabel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    OutcomeKind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    SentCount = table.Column<int>(type: "integer", nullable: false),
                    ControlCount = table.Column<int>(type: "integer", nullable: false),
                    TreatmentOutcome = table.Column<int>(type: "integer", nullable: false),
                    ControlOutcome = table.Column<int>(type: "integer", nullable: false),
                    RateDifferenceLow = table.Column<double>(type: "double precision", nullable: true),
                    RateDifferenceHigh = table.Column<double>(type: "double precision", nullable: true),
                    SpendDifferenceLow = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    SpendDifferenceHigh = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    NetValueEstimate = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    WindowStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    WindowEnd = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IncrementalRevenue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    NetValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaignresultsnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_campaignresultsnapshots_campaigns_CampaignId",
                        column: x => x.CampaignId,
                        principalTable: "campaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_campaigncouponlinks_CampaignId",
                table: "campaigncouponlinks",
                column: "CampaignId");

            migrationBuilder.CreateIndex(
                name: "IX_campaigncouponlinks_SpecialOfferCouponId",
                table: "campaigncouponlinks",
                column: "SpecialOfferCouponId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_campaigngroupmeasures_CampaignId_Group",
                table: "campaigngroupmeasures",
                columns: new[] { "CampaignId", "Group" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_campaignresultsnapshots_CampaignId_ComputedAt",
                table: "campaignresultsnapshots",
                columns: new[] { "CampaignId", "ComputedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "campaigncouponlinks");

            migrationBuilder.DropTable(
                name: "campaigngroupmeasures");

            migrationBuilder.DropTable(
                name: "campaignresultsnapshots");

            migrationBuilder.DropColumn(
                name: "EvidenceLabel",
                table: "campaignresults");

            migrationBuilder.DropColumn(
                name: "FinalizedAt",
                table: "campaignresults");

            migrationBuilder.DropColumn(
                name: "MeasurementVersion",
                table: "campaignresults");

            migrationBuilder.DropColumn(
                name: "NetValueEstimate",
                table: "campaignresults");

            migrationBuilder.DropColumn(
                name: "OutcomeKind",
                table: "campaignresults");

            migrationBuilder.DropColumn(
                name: "RateDifferenceHigh",
                table: "campaignresults");

            migrationBuilder.DropColumn(
                name: "RateDifferenceLow",
                table: "campaignresults");

            migrationBuilder.DropColumn(
                name: "SpendDifferenceHigh",
                table: "campaignresults");

            migrationBuilder.DropColumn(
                name: "SpendDifferenceLow",
                table: "campaignresults");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "campaignresults");
        }
    }
}
