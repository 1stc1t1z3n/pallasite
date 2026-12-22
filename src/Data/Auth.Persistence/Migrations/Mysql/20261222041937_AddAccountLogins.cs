using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Auth.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261222041937_AddAccountLogins : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "account_logins",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                AccountId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                At = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                Succeeded = table.Column<bool>(type: "tinyint(1)", nullable: false)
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
            })
            .Annotation("MySql:CharSet", "utf8mb4");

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
