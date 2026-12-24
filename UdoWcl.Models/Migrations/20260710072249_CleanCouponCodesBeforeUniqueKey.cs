using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class CleanCouponCodesBeforeUniqueKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Production DBs may have redemptions where CouponCode was never set.
            // NULL these out before the next migration adds the AK unique constraint,
            // otherwise the constraint will fail on rows that all share CouponCode = ''.
            migrationBuilder.Sql(
                "UPDATE redemptions SET \"CouponCode\" = NULL WHERE \"CouponCode\" = ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // No need to restore NULLs on rollback.
        }
    }
}
