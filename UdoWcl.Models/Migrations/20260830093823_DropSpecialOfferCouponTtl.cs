using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class DropSpecialOfferCouponTtl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Coupons no longer have an independent TTL. Align already-issued expiry
            // with the offer window so a Duration/UntilDateTime coupon does not die
            // earlier than ValidTo after this change.
            migrationBuilder.Sql("""
                UPDATE specialoffercoupons AS c
                SET "ExpiresAt" = o."ValidTo"
                FROM specialoffers AS o
                WHERE c."SpecialOfferId" = o."Id"
                  AND c."Status" = 'Issued';
                """);

            migrationBuilder.DropColumn(
                name: "CouponTtlMinutes",
                table: "specialoffers");

            migrationBuilder.DropColumn(
                name: "CouponTtlMode",
                table: "specialoffers");

            migrationBuilder.DropColumn(
                name: "CouponTtlUntil",
                table: "specialoffers");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CouponTtlMinutes",
                table: "specialoffers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CouponTtlMode",
                table: "specialoffers",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "CouponTtlUntil",
                table: "specialoffers",
                type: "timestamp with time zone",
                nullable: true);
        }
    }
}
