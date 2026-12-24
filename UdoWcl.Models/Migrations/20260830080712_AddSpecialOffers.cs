using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddSpecialOffers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "specialoffers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    ProductName = table.Column<string>(type: "text", nullable: false),
                    ProductDescription = table.Column<string>(type: "text", nullable: true),
                    CashPrice = table.Column<decimal>(type: "numeric", nullable: false),
                    TriggerType = table.Column<string>(type: "text", nullable: false),
                    TriggerThreshold = table.Column<decimal>(type: "numeric", nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    CouponTtlMode = table.Column<string>(type: "text", nullable: false),
                    CouponTtlMinutes = table.Column<int>(type: "integer", nullable: true),
                    CouponTtlUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MaxUsesEver = table.Column<int>(type: "integer", nullable: true),
                    UsesPerWindowCount = table.Column<int>(type: "integer", nullable: true),
                    UsesPerWindowDays = table.Column<int>(type: "integer", nullable: true),
                    MaxIssuesEver = table.Column<int>(type: "integer", nullable: true),
                    MemberCategoryId = table.Column<int>(type: "integer", nullable: true),
                    ImageUrl = table.Column<string>(type: "text", nullable: true),
                    ThumbnailUrl = table.Column<string>(type: "text", nullable: true),
                    TermsAndConditions = table.Column<string>(type: "text", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    // xmin is a PostgreSQL system column present on every row — never created explicitly.
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_specialoffers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_specialoffers_companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_specialoffers_membercategories_MemberCategoryId",
                        column: x => x.MemberCategoryId,
                        principalTable: "membercategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "specialoffercoupons",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SpecialOfferId = table.Column<int>(type: "integer", nullable: false),
                    MemberId = table.Column<int>(type: "integer", nullable: false),
                    StoreId = table.Column<int>(type: "integer", nullable: false),
                    QualifyingReceiptId = table.Column<string>(type: "text", nullable: false),
                    CycleKey = table.Column<string>(type: "text", nullable: false),
                    ProductNameSnapshot = table.Column<string>(type: "text", nullable: false),
                    CashPriceSnapshot = table.Column<decimal>(type: "numeric", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    CancelReason = table.Column<string>(type: "text", nullable: true),
                    IssuedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RedeemedByUserId = table.Column<string>(type: "text", nullable: true),
                    IdempotencyRef = table.Column<string>(type: "text", nullable: true),
                    // xmin is a PostgreSQL system column present on every row — never created explicitly.
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_specialoffercoupons", x => x.Id);
                    table.ForeignKey(
                        name: "FK_specialoffercoupons_aspnetusers_RedeemedByUserId",
                        column: x => x.RedeemedByUserId,
                        principalTable: "aspnetusers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_specialoffercoupons_members_MemberId",
                        column: x => x.MemberId,
                        principalTable: "members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_specialoffercoupons_receipts_QualifyingReceiptId",
                        column: x => x.QualifyingReceiptId,
                        principalTable: "receipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_specialoffercoupons_specialoffers_SpecialOfferId",
                        column: x => x.SpecialOfferId,
                        principalTable: "specialoffers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_specialoffercoupons_stores_StoreId",
                        column: x => x.StoreId,
                        principalTable: "stores",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "specialofferfuelcodes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SpecialOfferId = table.Column<int>(type: "integer", nullable: false),
                    FuelCode = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_specialofferfuelcodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_specialofferfuelcodes_specialoffers_SpecialOfferId",
                        column: x => x.SpecialOfferId,
                        principalTable: "specialoffers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "specialofferstores",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SpecialOfferId = table.Column<int>(type: "integer", nullable: false),
                    StoreId = table.Column<int>(type: "integer", nullable: false),
                    Allocation = table.Column<int>(type: "integer", nullable: false),
                    RedeemedCount = table.Column<int>(type: "integer", nullable: false),
                    MaxIssued = table.Column<int>(type: "integer", nullable: true),
                    IssueBuffer = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    // xmin is a PostgreSQL system column present on every row — never created explicitly.
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_specialofferstores", x => x.Id);
                    table.ForeignKey(
                        name: "FK_specialofferstores_specialoffers_SpecialOfferId",
                        column: x => x.SpecialOfferId,
                        principalTable: "specialoffers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_specialofferstores_stores_StoreId",
                        column: x => x.StoreId,
                        principalTable: "stores",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_specialoffercoupons_CycleKey",
                table: "specialoffercoupons",
                column: "CycleKey");

            migrationBuilder.CreateIndex(
                name: "IX_specialoffercoupons_MemberId_StoreId_Status",
                table: "specialoffercoupons",
                columns: new[] { "MemberId", "StoreId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_specialoffercoupons_QualifyingReceiptId",
                table: "specialoffercoupons",
                column: "QualifyingReceiptId");

            migrationBuilder.CreateIndex(
                name: "IX_specialoffercoupons_RedeemedByUserId",
                table: "specialoffercoupons",
                column: "RedeemedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_specialoffercoupons_SpecialOfferId_QualifyingReceiptId_Memb~",
                table: "specialoffercoupons",
                columns: new[] { "SpecialOfferId", "QualifyingReceiptId", "MemberId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_specialoffercoupons_SpecialOfferId_Status",
                table: "specialoffercoupons",
                columns: new[] { "SpecialOfferId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_specialoffercoupons_Status_ExpiresAt",
                table: "specialoffercoupons",
                columns: new[] { "Status", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_specialoffercoupons_StoreId",
                table: "specialoffercoupons",
                column: "StoreId");

            migrationBuilder.CreateIndex(
                name: "IX_specialofferfuelcodes_SpecialOfferId_FuelCode",
                table: "specialofferfuelcodes",
                columns: new[] { "SpecialOfferId", "FuelCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_specialoffers_CompanyId_IsActive",
                table: "specialoffers",
                columns: new[] { "CompanyId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_specialoffers_CompanyId_ValidFrom_ValidTo",
                table: "specialoffers",
                columns: new[] { "CompanyId", "ValidFrom", "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "IX_specialoffers_MemberCategoryId",
                table: "specialoffers",
                column: "MemberCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_specialofferstores_SpecialOfferId_StoreId",
                table: "specialofferstores",
                columns: new[] { "SpecialOfferId", "StoreId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_specialofferstores_StoreId",
                table: "specialofferstores",
                column: "StoreId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "specialoffercoupons");

            migrationBuilder.DropTable(
                name: "specialofferfuelcodes");

            migrationBuilder.DropTable(
                name: "specialofferstores");

            migrationBuilder.DropTable(
                name: "specialoffers");
        }
    }
}
