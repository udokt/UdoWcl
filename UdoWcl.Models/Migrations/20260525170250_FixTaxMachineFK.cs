using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class FixTaxMachineFK : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_receipts_taxmachines_TaxMachineSerialNumber",
                table: "receipts");

            migrationBuilder.AlterColumn<string>(
                name: "TaxMachineSerialNumber",
                table: "receipts",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.CreateIndex(
                name: "IX_receipts_TaxMachineSerial",
                table: "receipts",
                column: "TaxMachineSerial");

            migrationBuilder.CreateIndex(
                name: "IX_pendingreceipts_TaxMachineSerial",
                table: "pendingreceipts",
                column: "TaxMachineSerial");

            migrationBuilder.AddForeignKey(
                name: "FK_pendingreceipts_taxmachines_TaxMachineSerial",
                table: "pendingreceipts",
                column: "TaxMachineSerial",
                principalTable: "taxmachines",
                principalColumn: "SerialNumber",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_receipts_taxmachines_TaxMachineSerial",
                table: "receipts",
                column: "TaxMachineSerial",
                principalTable: "taxmachines",
                principalColumn: "SerialNumber",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_receipts_taxmachines_TaxMachineSerialNumber",
                table: "receipts",
                column: "TaxMachineSerialNumber",
                principalTable: "taxmachines",
                principalColumn: "SerialNumber");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_pendingreceipts_taxmachines_TaxMachineSerial",
                table: "pendingreceipts");

            migrationBuilder.DropForeignKey(
                name: "FK_receipts_taxmachines_TaxMachineSerial",
                table: "receipts");

            migrationBuilder.DropForeignKey(
                name: "FK_receipts_taxmachines_TaxMachineSerialNumber",
                table: "receipts");

            migrationBuilder.DropIndex(
                name: "IX_receipts_TaxMachineSerial",
                table: "receipts");

            migrationBuilder.DropIndex(
                name: "IX_pendingreceipts_TaxMachineSerial",
                table: "pendingreceipts");

            migrationBuilder.AlterColumn<string>(
                name: "TaxMachineSerialNumber",
                table: "receipts",
                type: "text",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_receipts_taxmachines_TaxMachineSerialNumber",
                table: "receipts",
                column: "TaxMachineSerialNumber",
                principalTable: "taxmachines",
                principalColumn: "SerialNumber",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
