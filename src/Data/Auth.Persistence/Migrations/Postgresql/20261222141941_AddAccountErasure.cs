using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Auth.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261222141941_AddAccountErasure : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "DeletedAt",
            table: "accounts",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "DeletionClaimedUntil",
            table: "accounts",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.UpdateData(
            table: "accounts",
            keyColumn: "Id",
            keyValue: new Guid("e34fd5ab-fb3b-428e-935b-7db5bd08a3e5"),
            columns: new[] { "DeletedAt", "DeletionClaimedUntil" },
            values: new object[] { null, null });

        migrationBuilder.CreateIndex(
            name: "IX_accounts_DeletionDueAt",
            table: "accounts",
            column: "DeletionDueAt");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_accounts_DeletionDueAt",
            table: "accounts");

        migrationBuilder.DropColumn(
            name: "DeletedAt",
            table: "accounts");

        migrationBuilder.DropColumn(
            name: "DeletionClaimedUntil",
            table: "accounts");
    }
}
