using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddCampaignKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "campaigns",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Offer");

            // Rule-less historical rows were broadcasts, not offer experiments.
            migrationBuilder.Sql("""
                UPDATE campaigns
                SET "Kind" = 'Announcement'
                WHERE "PointsRuleId" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Kind",
                table: "campaigns");
        }
    }
}
