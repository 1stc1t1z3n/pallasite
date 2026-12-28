using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Auth.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261228122725_AddEmailClaim : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ClaimedBy",
            table: "email_outbox",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "ClaimedUntil",
            table: "email_outbox",
            type: "timestamp with time zone",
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
