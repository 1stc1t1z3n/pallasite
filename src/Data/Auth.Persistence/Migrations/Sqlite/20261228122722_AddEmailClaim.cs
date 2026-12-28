using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Auth.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261228122722_AddEmailClaim : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ClaimedBy",
            table: "email_outbox",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ClaimedUntil",
            table: "email_outbox",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ClaimedBy",
            table: "email_outbox");

        migrationBuilder.DropColumn(
            name: "ClaimedUntil",
            table: "email_outbox");
    }
}
