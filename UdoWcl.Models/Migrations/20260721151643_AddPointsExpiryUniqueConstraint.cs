using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddPointsExpiryUniqueConstraint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_pointsexpiries_MemberId",
                table: "pointsexpiries");

            migrationBuilder.CreateIndex(
                name: "IX_pointsexpiries_MemberId_ExpiresAt_Points",
                table: "pointsexpiries",
                columns: new[] { "MemberId", "ExpiresAt", "Points" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_pointsexpiries_MemberId_ExpiresAt_Points",
                table: "pointsexpiries");

            migrationBuilder.CreateIndex(
                name: "IX_pointsexpiries_MemberId",
                table: "pointsexpiries",
                column: "MemberId");
        }
    }
}
