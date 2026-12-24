using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddAppUserStoreId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "StoreId",
                table: "aspnetusers",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_aspnetusers_StoreId",
                table: "aspnetusers",
                column: "StoreId");

            migrationBuilder.AddForeignKey(
                name: "FK_aspnetusers_stores_StoreId",
                table: "aspnetusers",
                column: "StoreId",
                principalTable: "stores",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_aspnetusers_stores_StoreId",
                table: "aspnetusers");

            migrationBuilder.DropIndex(
                name: "IX_aspnetusers_StoreId",
                table: "aspnetusers");

            migrationBuilder.DropColumn(
                name: "StoreId",
                table: "aspnetusers");
        }
    }
}
