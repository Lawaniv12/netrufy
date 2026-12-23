using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Netrufy.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class PlansAndSubscriptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SmsLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Purpose = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SmsLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SmsLogs_Communities_CommunityId",
                        column: x => x.CommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Subscriptions",
                columns: table => new
                {
                    CommunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    AccessEndsAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subscriptions", x => x.CommunityId);
                    table.CheckConstraint("CK_Subscriptions_Status", "[Status] IN ('trialing','active','cancelled','comped')");
                    table.ForeignKey(
                        name: "FK_Subscriptions_Communities_CommunityId",
                        column: x => x.CommunityId,
                        principalTable: "Communities",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_SmsLogs_CommunityId_SentAt",
                table: "SmsLogs",
                columns: new[] { "CommunityId", "SentAt" });

            // Churches that existed before plans were introduced keep full access, free of charge.
            migrationBuilder.Sql("""
                INSERT INTO [Subscriptions] ([CommunityId], [PlanCode], [Status], [AccessEndsAt], [CreatedAt], [UpdatedAt])
                SELECT [Id], 'church', 'comped', NULL, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET() FROM [Communities];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SmsLogs");

            migrationBuilder.DropTable(
                name: "Subscriptions");
        }
    }
}
