using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddCampaignCreatorAndNotificationDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateTime>(
                name: "SentAt",
                table: "notificationlogs",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTime),
                oldType: "timestamp with time zone");

            migrationBuilder.AddColumn<string>(
                name: "Body",
                table: "notificationlogs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "notificationlogs",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "Subject",
                table: "notificationlogs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CreatedById",
                table: "campaigns",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CreatedByUserId",
                table: "campaigns",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_campaigns_CreatedById",
                table: "campaigns",
                column: "CreatedById");

            migrationBuilder.AddForeignKey(
                name: "FK_campaigns_aspnetusers_CreatedById",
                table: "campaigns",
                column: "CreatedById",
                principalTable: "aspnetusers",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_campaigns_aspnetusers_CreatedById",
                table: "campaigns");

            migrationBuilder.DropIndex(
                name: "IX_campaigns_CreatedById",
                table: "campaigns");

            migrationBuilder.DropColumn(
                name: "Body",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "Subject",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "CreatedById",
                table: "campaigns");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "campaigns");

            migrationBuilder.AlterColumn<DateTime>(
                name: "SentAt",
                table: "notificationlogs",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified),
                oldClrType: typeof(DateTime),
                oldType: "timestamp with time zone",
                oldNullable: true);
        }
    }
}
