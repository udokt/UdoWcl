using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddMemberXminConcurrencyToken : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // No-op: "xmin" is PostgreSQL's built-in system column, already present on every
            // table row. We only added it to the EF model as a concurrency token, so there is
            // no actual schema change to apply here.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // No-op — see Up().
        }
    }
}
