using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class NullifyBlankCouponCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Production DB had redemptions with CouponCode = '' (set by defaultValue in a prior migration).
            // These must be NULL before any CouponOrderTracking insert can succeed against the AK constraint.
            migrationBuilder.Sql(
                "UPDATE redemptions SET \"CouponCode\" = NULL WHERE \"CouponCode\" = ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
