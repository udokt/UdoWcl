using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddCouponValidHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CouponValidHours",
                table: "specialoffers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CouponValidHours",
                table: "specialofferpackages",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CouponValidHours",
                table: "specialoffers");

            migrationBuilder.DropColumn(
                name: "CouponValidHours",
                table: "specialofferpackages");
        }
    }
}
