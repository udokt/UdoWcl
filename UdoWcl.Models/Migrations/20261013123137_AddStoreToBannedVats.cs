using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddStoreToBannedVats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing bans were company-wide and cannot be mapped to a store.
            // Operators re-enter them. Must run before the NOT NULL column is added.
            migrationBuilder.Sql("DELETE FROM bannedvats;");

            migrationBuilder.DropIndex(
                name: "IX_bannedvats_CompanyId_VatNumber",
                table: "bannedvats");

            migrationBuilder.AddColumn<int>(
                name: "StoreId",
                table: "bannedvats",
                type: "integer",
                nullable: false);

            migrationBuilder.CreateIndex(
                name: "IX_bannedvats_CompanyId",
                table: "bannedvats",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_bannedvats_StoreId_VatNumber",
                table: "bannedvats",
                columns: new[] { "StoreId", "VatNumber" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_bannedvats_stores_StoreId",
                table: "bannedvats",
                column: "StoreId",
                principalTable: "stores",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_bannedvats_stores_StoreId",
                table: "bannedvats");

            migrationBuilder.DropIndex(
                name: "IX_bannedvats_CompanyId",
                table: "bannedvats");

            migrationBuilder.DropIndex(
                name: "IX_bannedvats_StoreId_VatNumber",
                table: "bannedvats");

            migrationBuilder.DropColumn(
                name: "StoreId",
                table: "bannedvats");

            migrationBuilder.CreateIndex(
                name: "IX_bannedvats_CompanyId_VatNumber",
                table: "bannedvats",
                columns: new[] { "CompanyId", "VatNumber" },
                unique: true);
        }
    }
}
