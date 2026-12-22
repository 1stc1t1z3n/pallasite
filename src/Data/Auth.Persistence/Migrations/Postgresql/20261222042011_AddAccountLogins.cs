using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Auth.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261222042011_AddAccountLogins : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "account_logins",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Succeeded = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_account_logins", x => x.Id);
                table.ForeignKey(
                    name: "FK_account_logins_accounts_AccountId",
                    column: x => x.AccountId,
                    principalTable: "accounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_account_events_At",
            table: "account_events",
            column: "At");

        migrationBuilder.CreateIndex(
            name: "IX_account_logins_AccountId_At",
            table: "account_logins",
            columns: new[] { "AccountId", "At" });

        migrationBuilder.CreateIndex(
            name: "IX_account_logins_At",
            table: "account_logins",
            column: "At");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "account_logins");

        migrationBuilder.DropIndex(
            name: "IX_account_events_At",
            table: "account_events");
    }
}
