using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddQivosImportColumnsToMember : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "EmailOptOutDate",
                table: "members",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "QivosId",
                table: "members",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Region",
                table: "members",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SmsOptOutDate",
                table: "members",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ViberOptOutDate",
                table: "members",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EmailOptOutDate",
                table: "members");

            migrationBuilder.DropColumn(
                name: "QivosId",
                table: "members");

            migrationBuilder.DropColumn(
                name: "Region",
                table: "members");

            migrationBuilder.DropColumn(
                name: "SmsOptOutDate",
                table: "members");

            migrationBuilder.DropColumn(
                name: "ViberOptOutDate",
                table: "members");
        }
    }
}
