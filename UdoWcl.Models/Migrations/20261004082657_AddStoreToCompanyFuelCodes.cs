using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddStoreToCompanyFuelCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_companyfuelcodes_CompanyId_FuelCode",
                table: "companyfuelcodes");

            migrationBuilder.AddColumn<int>(
                name: "StoreId",
                table: "companyfuelcodes",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_companyfuelcodes_Company_FuelCode_Generic",
                table: "companyfuelcodes",
                columns: new[] { "CompanyId", "FuelCode" },
                unique: true,
                filter: "\"StoreId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_companyfuelcodes_Company_Store_FuelCode",
                table: "companyfuelcodes",
                columns: new[] { "CompanyId", "StoreId", "FuelCode" },
                unique: true,
                filter: "\"StoreId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_companyfuelcodes_StoreId",
                table: "companyfuelcodes",
                column: "StoreId");

            migrationBuilder.AddForeignKey(
                name: "FK_companyfuelcodes_stores_StoreId",
                table: "companyfuelcodes",
                column: "StoreId",
                principalTable: "stores",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_companyfuelcodes_stores_StoreId",
                table: "companyfuelcodes");

            migrationBuilder.DropIndex(
                name: "IX_companyfuelcodes_Company_FuelCode_Generic",
                table: "companyfuelcodes");

            migrationBuilder.DropIndex(
                name: "IX_companyfuelcodes_Company_Store_FuelCode",
                table: "companyfuelcodes");

            migrationBuilder.DropIndex(
                name: "IX_companyfuelcodes_StoreId",
                table: "companyfuelcodes");

            migrationBuilder.DropColumn(
                name: "StoreId",
                table: "companyfuelcodes");

            migrationBuilder.CreateIndex(
                name: "IX_companyfuelcodes_CompanyId_FuelCode",
                table: "companyfuelcodes",
                columns: new[] { "CompanyId", "FuelCode" },
                unique: true);
        }
    }
}
