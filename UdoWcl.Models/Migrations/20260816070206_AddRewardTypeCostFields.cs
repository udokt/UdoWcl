using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddRewardTypeCostFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "EstimatedCost",
                table: "rewardtypes",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "FundedCost",
                table: "rewardtypes",
                type: "double precision",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EstimatedCost",
                table: "rewardtypes");

            migrationBuilder.DropColumn(
                name: "FundedCost",
                table: "rewardtypes");
        }
    }
}
