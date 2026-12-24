using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditLogIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_auditlogs_CompanyId_CreatedAt",
                table: "auditlogs",
                columns: new[] { "CompanyId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_auditlogs_EntityName_EntityId",
                table: "auditlogs",
                columns: new[] { "EntityName", "EntityId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_auditlogs_CompanyId_CreatedAt",
                table: "auditlogs");

            migrationBuilder.DropIndex(
                name: "IX_auditlogs_EntityName_EntityId",
                table: "auditlogs");
        }
    }
}
