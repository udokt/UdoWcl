using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddStoreIdAndScanSourceToReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Step 1: Add ScanSource column as NOT NULL with default value (0 = PosTerminal)
            migrationBuilder.AddColumn<int>(
                name: "ScanSource",
                table: "receipts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Step 2: Add StoreId column initially as NULLABLE to avoid FK constraint violation
            migrationBuilder.AddColumn<int>(
                name: "StoreId",
                table: "receipts",
                type: "integer",
                nullable: true);

            // Step 3: For each receipt, derive StoreId from the associated TaxMachine
            // This assumes the TaxMachine has a StoreId FK that we can use
            migrationBuilder.Sql(
                @"UPDATE receipts r
                  SET ""StoreId"" = tm.""StoreId""
                  FROM taxmachines tm
                  WHERE r.""TaxMachineSerial"" = tm.""SerialNumber"";");

            // Step 4: Now that all receipts have a StoreId, make the column NOT NULL
            migrationBuilder.AlterColumn<int>(
                name: "StoreId",
                table: "receipts",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            // Step 5: Create index on StoreId for better query performance
            migrationBuilder.CreateIndex(
                name: "IX_receipts_StoreId",
                table: "receipts",
                column: "StoreId");

            // Step 6: Add foreign key constraint for StoreId -> stores table
            migrationBuilder.AddForeignKey(
                name: "FK_receipts_stores_StoreId",
                table: "receipts",
                column: "StoreId",
                principalTable: "stores",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_receipts_stores_StoreId",
                table: "receipts");

            migrationBuilder.DropIndex(
                name: "IX_receipts_StoreId",
                table: "receipts");

            migrationBuilder.DropColumn(
                name: "ScanSource",
                table: "receipts");

            migrationBuilder.DropColumn(
                name: "StoreId",
                table: "receipts");
        }
    }
}
