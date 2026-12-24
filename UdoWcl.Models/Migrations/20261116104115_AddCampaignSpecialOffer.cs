using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddCampaignSpecialOffer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SpecialOfferId",
                table: "campaigns",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_campaigns_SpecialOfferId",
                table: "campaigns",
                column: "SpecialOfferId");

            migrationBuilder.AddForeignKey(
                name: "FK_campaigns_specialoffers_SpecialOfferId",
                table: "campaigns",
                column: "SpecialOfferId",
                principalTable: "specialoffers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_campaigns_specialoffers_SpecialOfferId",
                table: "campaigns");

            migrationBuilder.DropIndex(
                name: "IX_campaigns_SpecialOfferId",
                table: "campaigns");

            migrationBuilder.DropColumn(
                name: "SpecialOfferId",
                table: "campaigns");
        }
    }
}
