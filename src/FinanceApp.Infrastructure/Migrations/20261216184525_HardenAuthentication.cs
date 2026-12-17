using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceApp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class HardenAuthentication : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MfaChallengeFailures",
                table: "users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "MfaChallengeId",
                table: "users",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MfaPendingSecret",
                table: "users",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            // Every password so far was hashed by ASP.NET Core Identity's PBKDF2 (format v3 starts with byte 0x01,
            // "AQAAAA" in Base64); the column said "argon2id", which was never used.
            migrationBuilder.Sql("""UPDATE users SET "PasswordHashVersion" = 'pbkdf2-v3' WHERE "PasswordHashVersion" = 'argon2id' AND "PasswordHash" LIKE 'AQAAAA%';""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""UPDATE users SET "PasswordHashVersion" = 'argon2id' WHERE "PasswordHashVersion" = 'pbkdf2-v3';""");

            migrationBuilder.DropColumn(
                name: "MfaChallengeFailures",
                table: "users");

            migrationBuilder.DropColumn(
                name: "MfaChallengeId",
                table: "users");

            migrationBuilder.DropColumn(
                name: "MfaPendingSecret",
                table: "users");
        }
    }
}
