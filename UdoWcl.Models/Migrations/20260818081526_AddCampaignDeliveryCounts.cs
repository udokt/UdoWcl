using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddCampaignDeliveryCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AcceptedCount",
                table: "campaigns",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "RejectedCount",
                table: "campaigns",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SendFailedCount",
                table: "campaigns",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Historical campaigns only stored Sent/Failed on NotificationLog.
            // Treat the provider-reject error text as Rejected; all other failures as SendFailed.
            migrationBuilder.Sql("""
                UPDATE campaigns c
                SET
                    "AcceptedCount" = COALESCE(x.accepted, 0),
                    "RejectedCount" = COALESCE(x.rejected, 0),
                    "SendFailedCount" = COALESCE(x.send_failed, 0)
                FROM (
                    SELECT
                        "CampaignId",
                        COUNT(*) FILTER (WHERE "Status" = 'Sent') AS accepted,
                        COUNT(*) FILTER (WHERE "Status" = 'Failed' AND "ErrorMessage" = 'Rejected by provider') AS rejected,
                        COUNT(*) FILTER (WHERE "Status" = 'Failed' AND COALESCE("ErrorMessage", '') <> 'Rejected by provider') AS send_failed
                    FROM notificationlogs
                    WHERE "CampaignId" IS NOT NULL
                    GROUP BY "CampaignId"
                ) x
                WHERE c."Id" = x."CampaignId";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AcceptedCount",
                table: "campaigns");

            migrationBuilder.DropColumn(
                name: "RejectedCount",
                table: "campaigns");

            migrationBuilder.DropColumn(
                name: "SendFailedCount",
                table: "campaigns");
        }
    }
}
