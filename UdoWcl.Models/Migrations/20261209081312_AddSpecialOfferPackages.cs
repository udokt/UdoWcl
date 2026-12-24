using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddSpecialOfferPackages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PackageId",
                table: "specialoffers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCost",
                table: "specialoffers",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SpecialOfferPackageId",
                table: "specialoffercoupons",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCostSnapshot",
                table: "specialoffercoupons",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SpecialOfferPackageId",
                table: "campaigns",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "specialofferpackages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    TriggerType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    TriggerThreshold = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    FuelCodes = table.Column<List<string>>(type: "text[]", nullable: false),
                    MaxUsesEver = table.Column<int>(type: "integer", nullable: true),
                    UsesPerWindowCount = table.Column<int>(type: "integer", nullable: true),
                    UsesPerWindowDays = table.Column<int>(type: "integer", nullable: true),
                    MaxIssuesEver = table.Column<int>(type: "integer", nullable: true),
                    MemberCategoryId = table.Column<int>(type: "integer", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_specialofferpackages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_specialofferpackages_companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_specialofferpackages_membercategories_MemberCategoryId",
                        column: x => x.MemberCategoryId,
                        principalTable: "membercategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_specialoffers_PackageId",
                table: "specialoffers",
                column: "PackageId");

            migrationBuilder.CreateIndex(
                name: "IX_specialoffercoupons_SpecialOfferPackageId",
                table: "specialoffercoupons",
                column: "SpecialOfferPackageId");

            migrationBuilder.CreateIndex(
                name: "IX_campaigns_SpecialOfferPackageId",
                table: "campaigns",
                column: "SpecialOfferPackageId");

            migrationBuilder.CreateIndex(
                name: "IX_specialofferpackages_CompanyId_IsActive",
                table: "specialofferpackages",
                columns: new[] { "CompanyId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_specialofferpackages_MemberCategoryId",
                table: "specialofferpackages",
                column: "MemberCategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_campaigns_specialofferpackages_SpecialOfferPackageId",
                table: "campaigns",
                column: "SpecialOfferPackageId",
                principalTable: "specialofferpackages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_specialoffercoupons_specialofferpackages_SpecialOfferPackag~",
                table: "specialoffercoupons",
                column: "SpecialOfferPackageId",
                principalTable: "specialofferpackages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_specialoffers_specialofferpackages_PackageId",
                table: "specialoffers",
                column: "PackageId",
                principalTable: "specialofferpackages",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_campaigns_specialofferpackages_SpecialOfferPackageId",
                table: "campaigns");

            migrationBuilder.DropForeignKey(
                name: "FK_specialoffercoupons_specialofferpackages_SpecialOfferPackag~",
                table: "specialoffercoupons");

            migrationBuilder.DropForeignKey(
                name: "FK_specialoffers_specialofferpackages_PackageId",
                table: "specialoffers");

            migrationBuilder.DropTable(
                name: "specialofferpackages");

            migrationBuilder.DropIndex(
                name: "IX_specialoffers_PackageId",
                table: "specialoffers");

            migrationBuilder.DropIndex(
                name: "IX_specialoffercoupons_SpecialOfferPackageId",
                table: "specialoffercoupons");

            migrationBuilder.DropIndex(
                name: "IX_campaigns_SpecialOfferPackageId",
                table: "campaigns");

            migrationBuilder.DropColumn(
                name: "PackageId",
                table: "specialoffers");

            migrationBuilder.DropColumn(
                name: "UnitCost",
                table: "specialoffers");

            migrationBuilder.DropColumn(
                name: "SpecialOfferPackageId",
                table: "specialoffercoupons");

            migrationBuilder.DropColumn(
                name: "UnitCostSnapshot",
                table: "specialoffercoupons");

            migrationBuilder.DropColumn(
                name: "SpecialOfferPackageId",
                table: "campaigns");
        }
    }
}
