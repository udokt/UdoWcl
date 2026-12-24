using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddReceiptBrowseIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_receipts_MemberId",
                table: "receipts");

            migrationBuilder.DropIndex(
                name: "IX_receipts_StoreId",
                table: "receipts");

            migrationBuilder.CreateIndex(
                name: "IX_receipts_MemberId_ReceiptDateTime",
                table: "receipts",
                columns: new[] { "MemberId", "ReceiptDateTime" });

            migrationBuilder.CreateIndex(
                name: "IX_receipts_StoreId_ReceiptDateTime",
                table: "receipts",
                columns: new[] { "StoreId", "ReceiptDateTime" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_receipts_MemberId_ReceiptDateTime",
                table: "receipts");

            migrationBuilder.DropIndex(
                name: "IX_receipts_StoreId_ReceiptDateTime",
                table: "receipts");

            migrationBuilder.CreateIndex(
                name: "IX_receipts_MemberId",
                table: "receipts",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "IX_receipts_StoreId",
                table: "receipts",
                column: "StoreId");
        }
    }
}
