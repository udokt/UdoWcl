using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddAadeSmallReceiptDailyCap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AadeSmallReceiptMaxPerDay",
                table: "rewardschemes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AadeSmallReceiptThresholdEuro",
                table: "rewardschemes",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AadeSmallReceiptMaxPerDay",
                table: "rewardschemes");

            migrationBuilder.DropColumn(
                name: "AadeSmallReceiptThresholdEuro",
                table: "rewardschemes");
        }
    }
}
