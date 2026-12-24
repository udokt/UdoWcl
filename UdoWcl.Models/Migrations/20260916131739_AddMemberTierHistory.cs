using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddMemberTierHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "membertierhistories",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MemberId = table.Column<int>(type: "integer", nullable: false),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    PreviousCategoryId = table.Column<int>(type: "integer", nullable: true),
                    NewCategoryId = table.Column<int>(type: "integer", nullable: true),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Reason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_membertierhistories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_membertierhistories_membercategories_NewCategoryId",
                        column: x => x.NewCategoryId,
                        principalTable: "membercategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_membertierhistories_membercategories_PreviousCategoryId",
                        column: x => x.PreviousCategoryId,
                        principalTable: "membercategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_membertierhistories_members_MemberId",
                        column: x => x.MemberId,
                        principalTable: "members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_membertierhistories_CompanyId_ChangedAt",
                table: "membertierhistories",
                columns: new[] { "CompanyId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_membertierhistories_MemberId_ChangedAt",
                table: "membertierhistories",
                columns: new[] { "MemberId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_membertierhistories_NewCategoryId",
                table: "membertierhistories",
                column: "NewCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_membertierhistories_PreviousCategoryId",
                table: "membertierhistories",
                column: "PreviousCategoryId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "membertierhistories");
        }
    }
}
