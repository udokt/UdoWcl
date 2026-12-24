using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddDailyReceiptLimitAndRewardCaps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MaxIssuedPerMember",
                table: "rewardtypes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaxReceiptsPerDay",
                table: "rewardschemes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "BypassDailyReceiptLimit",
                table: "members",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaxIssuedPerMember",
                table: "rewardtypes");

            migrationBuilder.DropColumn(
                name: "MaxReceiptsPerDay",
                table: "rewardschemes");

            migrationBuilder.DropColumn(
                name: "BypassDailyReceiptLimit",
                table: "members");
        }
    }
}
