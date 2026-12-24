using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddRedemptionCostSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "EstimatedCost",
                table: "redemptions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FundedCost",
                table: "redemptions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            // Best-effort backfill for pre-existing redemptions: snapshot the reward type's
            // *current* cost fields since no historical value was captured before this change.
            // This is an approximation for old rows only; every redemption going forward stores
            // its own true point-in-time snapshot and is never affected by later RewardType edits.
            migrationBuilder.Sql(@"
                UPDATE redemptions r
                SET ""FundedCost""    = rt.""FundedCost"",
                    ""EstimatedCost"" = rt.""EstimatedCost""
                FROM rewardtypes rt
                WHERE r.""RewardTypeId"" = rt.""Id"";
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EstimatedCost",
                table: "redemptions");

            migrationBuilder.DropColumn(
                name: "FundedCost",
                table: "redemptions");
        }
    }
}
