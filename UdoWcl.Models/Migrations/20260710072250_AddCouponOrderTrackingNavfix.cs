using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddCouponOrderTrackingNavfix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "CouponCode",
                table: "redemptions",
                type: "text",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OrderTrackingCouponCode",
                table: "redemptions",
                type: "text",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_redemptions_CouponCode",
                table: "redemptions",
                column: "CouponCode");

            migrationBuilder.CreateTable(
                name: "couponordertrackings",
                columns: table => new
                {
                    CouponCode = table.Column<string>(type: "text", nullable: false),
                    ShopName = table.Column<string>(type: "text", nullable: true),
                    ShippingDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Price = table.Column<decimal>(type: "numeric", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_couponordertrackings", x => x.CouponCode);
                    table.ForeignKey(
                        name: "FK_couponordertrackings_redemptions_CouponCode",
                        column: x => x.CouponCode,
                        principalTable: "redemptions",
                        principalColumn: "CouponCode",
                        onDelete: ReferentialAction.Cascade);
                });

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

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_redemptions_couponordertrackings_OrderTrackingCouponCode",
                table: "redemptions");

            migrationBuilder.DropTable(
                name: "couponordertrackings");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_redemptions_CouponCode",
                table: "redemptions");

            migrationBuilder.DropIndex(
                name: "IX_redemptions_OrderTrackingCouponCode",
                table: "redemptions");

            migrationBuilder.DropColumn(
                name: "OrderTrackingCouponCode",
                table: "redemptions");

            migrationBuilder.AlterColumn<string>(
                name: "CouponCode",
                table: "redemptions",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");
        }
    }
}
