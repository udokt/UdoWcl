using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationLogMemberSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "SnapshotAt",
                table: "notificationlogs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SnapshotCategoryId",
                table: "notificationlogs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SnapshotCategoryName",
                table: "notificationlogs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SnapshotConsentEmail",
                table: "notificationlogs",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SnapshotConsentSms",
                table: "notificationlogs",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SnapshotConsentViber",
                table: "notificationlogs",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SnapshotLastReceiptAt",
                table: "notificationlogs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SnapshotLifetimePoints",
                table: "notificationlogs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SnapshotReceiptCount",
                table: "notificationlogs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SnapshotTotalSpend",
                table: "notificationlogs",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SnapshotUsablePoints",
                table: "notificationlogs",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SnapshotAt",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "SnapshotCategoryId",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "SnapshotCategoryName",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "SnapshotConsentEmail",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "SnapshotConsentSms",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "SnapshotConsentViber",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "SnapshotLastReceiptAt",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "SnapshotLifetimePoints",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "SnapshotReceiptCount",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "SnapshotTotalSpend",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "SnapshotUsablePoints",
                table: "notificationlogs");
        }
    }
}
