using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddPointsRuleExcludedStores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "pointsruleexcludedstores",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PointsRuleId = table.Column<int>(type: "integer", nullable: false),
                    StoreId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pointsruleexcludedstores", x => x.Id);
                    table.ForeignKey(
                        name: "FK_pointsruleexcludedstores_pointsrules_PointsRuleId",
                        column: x => x.PointsRuleId,
                        principalTable: "pointsrules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_pointsruleexcludedstores_stores_StoreId",
                        column: x => x.StoreId,
                        principalTable: "stores",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_pointsruleexcludedstores_PointsRuleId_StoreId",
                table: "pointsruleexcludedstores",
                columns: new[] { "PointsRuleId", "StoreId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pointsruleexcludedstores_StoreId",
                table: "pointsruleexcludedstores",
                column: "StoreId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pointsruleexcludedstores");
        }
    }
}
