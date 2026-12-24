using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationLogDeliveryStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DeliveredAt",
                table: "notificationlogs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryStatus",
                table: "notificationlogs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeliveryStatusUpdatedAt",
                table: "notificationlogs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_notificationlogs_ProviderMessageId",
                table: "notificationlogs",
                column: "ProviderMessageId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_notificationlogs_ProviderMessageId",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "DeliveredAt",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "DeliveryStatus",
                table: "notificationlogs");

            migrationBuilder.DropColumn(
                name: "DeliveryStatusUpdatedAt",
                table: "notificationlogs");
        }
    }
}
