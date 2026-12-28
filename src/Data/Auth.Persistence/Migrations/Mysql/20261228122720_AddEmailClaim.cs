using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Auth.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261228122720_AddEmailClaim : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ClaimedBy",
            table: "email_outbox",
            type: "char(36)",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ClaimedUntil",
            table: "email_outbox",
            type: "datetime(6)",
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
