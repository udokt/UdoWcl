using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddPointsExpiryRemainingPoints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RemainingPoints",
                table: "pointsexpiries",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_pointsexpiries_MemberId_IsExpired_ExpiresAt",
                table: "pointsexpiries",
                columns: new[] { "MemberId", "IsExpired", "ExpiresAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_pointsexpiries_MemberId_IsExpired_ExpiresAt",
                table: "pointsexpiries");

            migrationBuilder.DropColumn(
                name: "RemainingPoints",
                table: "pointsexpiries");
        }
    }
}
