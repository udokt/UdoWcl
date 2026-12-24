using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class FixCouponOrderTrackingNav : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_redemptions_couponordertrackings_OrderTrackingCouponCode",
                table: "redemptions");

            migrationBuilder.DropIndex(
                name: "IX_redemptions_OrderTrackingCouponCode",
                table: "redemptions");

            migrationBuilder.DropColumn(
                name: "OrderTrackingCouponCode",
                table: "redemptions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OrderTrackingCouponCode",
                table: "redemptions",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_redemptions_OrderTrackingCouponCode",
                table: "redemptions",
                column: "OrderTrackingCouponCode");

            migrationBuilder.AddForeignKey(
                name: "FK_redemptions_couponordertrackings_OrderTrackingCouponCode",
                table: "redemptions",
                column: "OrderTrackingCouponCode",
                principalTable: "couponordertrackings",
                principalColumn: "CouponCode");
        }
    }
}
