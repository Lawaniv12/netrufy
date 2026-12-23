using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Netrufy.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ChurchSignupAndSetup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UnitRole",
                table: "Invites",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "member");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SetupCompletedAt",
                table: "Communities",
                type: "datetimeoffset",
                nullable: true);

            // Churches that existed before self-service sign-up were set up by hand, so they skip the setup steps.
            migrationBuilder.Sql("UPDATE [Communities] SET [SetupCompletedAt] = [CreatedAt] WHERE [SetupCompletedAt] IS NULL;");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Invites_UnitRole",
                table: "Invites",
                sql: "[UnitRole] IN ('member','leader')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Invites_UnitRole",
                table: "Invites");

            migrationBuilder.DropColumn(
                name: "UnitRole",
                table: "Invites");

            migrationBuilder.DropColumn(
                name: "SetupCompletedAt",
                table: "Communities");
        }
    }
}
