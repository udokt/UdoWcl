using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddMemberConsentEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "memberconsentevents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MemberId = table.Column<int>(type: "integer", nullable: false),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    Channel = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Granted = table.Column<bool>(type: "boolean", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ActorType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ActorUserId = table.Column<string>(type: "text", nullable: true),
                    PolicyDocumentSlug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    PolicyVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    IpAddress = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Notes = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_memberconsentevents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_memberconsentevents_members_MemberId",
                        column: x => x.MemberId,
                        principalTable: "members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_memberconsentevents_CompanyId_OccurredAt",
                table: "memberconsentevents",
                columns: new[] { "CompanyId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_memberconsentevents_MemberId_Channel_OccurredAt",
                table: "memberconsentevents",
                columns: new[] { "MemberId", "Channel", "OccurredAt" });

            // Backfill the current consent state of existing members, one row per channel.
            // Without this every pre-existing member would have consent flags that the history
            // cannot explain, which is exactly the gap this table is meant to close. These rows
            // are marked 'Backfill' and carry no policy version: they record a state inherited
            // from before the trail existed, not an observed decision.
            //
            // Timestamp is the best available evidence: the opt-in date for a granted channel,
            // the channel's opt-out date for a revoked one, falling back to registration date.
            foreach (var (channel, grantedColumn, optOutColumn) in new[]
                     {
                         ("Sms",   "ConsentSms",   "SmsOptOutDate"),
                         ("Email", "ConsentEmail", "EmailOptOutDate"),
                         ("Viber", "ConsentViber", "ViberOptOutDate")
                     })
            {
                migrationBuilder.Sql($"""
                    INSERT INTO "memberconsentevents"
                        ("MemberId", "CompanyId", "Channel", "Granted", "OccurredAt",
                         "Source", "ActorType", "Notes")
                    SELECT
                        m."Id",
                        m."CompanyId",
                        '{channel}',
                        m."{grantedColumn}",
                        COALESCE(
                            CASE WHEN m."{grantedColumn}" THEN m."ConsentDate" ELSE m."{optOutColumn}" END,
                            m."RegDate"),
                        'Backfill',
                        'System',
                        'Reconstructed from pre-history consent flags; exact decision time and actor unknown'
                    FROM "members" m;
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "memberconsentevents");
        }
    }
}
