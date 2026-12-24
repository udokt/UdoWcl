using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddRewardSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MaxRedemptionsPerMember",
                table: "rewardtypes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RewardKind",
                table: "rewardtypes",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "TermsAndConditions",
                table: "rewardtypes",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SchemeId",
                table: "pointsrules",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PointsRuleId",
                table: "membertransactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceiptId",
                table: "membertransactions",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "redemptions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MemberId = table.Column<int>(type: "integer", nullable: false),
                    RewardTypeId = table.Column<int>(type: "integer", nullable: false),
                    MemberTransactionId = table.Column<int>(type: "integer", nullable: false),
                    PointsSpent = table.Column<int>(type: "integer", nullable: false),
                    Value = table.Column<double>(type: "double precision", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    CouponCode = table.Column<string>(type: "text", nullable: true),
                    IssuedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RedeemedAtStoreId = table.Column<int>(type: "integer", nullable: true),
                    RedeemedByUserId = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_redemptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_redemptions_aspnetusers_RedeemedByUserId",
                        column: x => x.RedeemedByUserId,
                        principalTable: "aspnetusers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_redemptions_members_MemberId",
                        column: x => x.MemberId,
                        principalTable: "members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_redemptions_membertransactions_MemberTransactionId",
                        column: x => x.MemberTransactionId,
                        principalTable: "membertransactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_redemptions_rewardtypes_RewardTypeId",
                        column: x => x.RewardTypeId,
                        principalTable: "rewardtypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_redemptions_stores_RedeemedAtStoreId",
                        column: x => x.RedeemedAtStoreId,
                        principalTable: "stores",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "rewardschemes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    PointsCurrencyName = table.Column<string>(type: "text", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    DefaultPointsPerEuro = table.Column<decimal>(type: "numeric", nullable: false),
                    DefaultPointsPerLitre = table.Column<decimal>(type: "numeric", nullable: false),
                    MinReceiptValueCents = table.Column<int>(type: "integer", nullable: false),
                    MinPointsToRedeem = table.Column<int>(type: "integer", nullable: false),
                    RedeemStepPoints = table.Column<int>(type: "integer", nullable: false),
                    ExpiryPolicy = table.Column<string>(type: "text", nullable: false),
                    ExpiryMonths = table.Column<int>(type: "integer", nullable: true),
                    AutoUpgradeTier = table.Column<bool>(type: "boolean", nullable: false),
                    AutoDowngradeTier = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rewardschemes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_rewardschemes_companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_pointsrules_SchemeId",
                table: "pointsrules",
                column: "SchemeId");

            migrationBuilder.CreateIndex(
                name: "IX_membertransactions_PointsRuleId",
                table: "membertransactions",
                column: "PointsRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_membertransactions_ReceiptId",
                table: "membertransactions",
                column: "ReceiptId");

            migrationBuilder.CreateIndex(
                name: "IX_redemptions_MemberId",
                table: "redemptions",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "IX_redemptions_MemberTransactionId",
                table: "redemptions",
                column: "MemberTransactionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_redemptions_RedeemedAtStoreId",
                table: "redemptions",
                column: "RedeemedAtStoreId");

            migrationBuilder.CreateIndex(
                name: "IX_redemptions_RedeemedByUserId",
                table: "redemptions",
                column: "RedeemedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_redemptions_RewardTypeId",
                table: "redemptions",
                column: "RewardTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_rewardschemes_CompanyId",
                table: "rewardschemes",
                column: "CompanyId");

            migrationBuilder.AddForeignKey(
                name: "FK_membertransactions_pointsrules_PointsRuleId",
                table: "membertransactions",
                column: "PointsRuleId",
                principalTable: "pointsrules",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_membertransactions_receipts_ReceiptId",
                table: "membertransactions",
                column: "ReceiptId",
                principalTable: "receipts",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_pointsrules_rewardschemes_SchemeId",
                table: "pointsrules",
                column: "SchemeId",
                principalTable: "rewardschemes",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_membertransactions_pointsrules_PointsRuleId",
                table: "membertransactions");

            migrationBuilder.DropForeignKey(
                name: "FK_membertransactions_receipts_ReceiptId",
                table: "membertransactions");

            migrationBuilder.DropForeignKey(
                name: "FK_pointsrules_rewardschemes_SchemeId",
                table: "pointsrules");

            migrationBuilder.DropTable(
                name: "redemptions");

            migrationBuilder.DropTable(
                name: "rewardschemes");

            migrationBuilder.DropIndex(
                name: "IX_pointsrules_SchemeId",
                table: "pointsrules");

            migrationBuilder.DropIndex(
                name: "IX_membertransactions_PointsRuleId",
                table: "membertransactions");

            migrationBuilder.DropIndex(
                name: "IX_membertransactions_ReceiptId",
                table: "membertransactions");

            migrationBuilder.DropColumn(
                name: "MaxRedemptionsPerMember",
                table: "rewardtypes");

            migrationBuilder.DropColumn(
                name: "RewardKind",
                table: "rewardtypes");

            migrationBuilder.DropColumn(
                name: "TermsAndConditions",
                table: "rewardtypes");

            migrationBuilder.DropColumn(
                name: "SchemeId",
                table: "pointsrules");

            migrationBuilder.DropColumn(
                name: "PointsRuleId",
                table: "membertransactions");

            migrationBuilder.DropColumn(
                name: "ReceiptId",
                table: "membertransactions");
        }
    }
}
