using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261222220724_AddMarketLimits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Announced",
            table: "MarketListings",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "Frozen",
            table: "MarketBalances",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "HeldAt",
            table: "MarketBalances",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "HeldBy",
            table: "MarketBalances",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "HeldReason",
            table: "MarketBalances",
            type: "TEXT",
            maxLength: 255,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Announced",
            table: "MarketListings");

        migrationBuilder.DropColumn(
            name: "Frozen",
            table: "MarketBalances");

        migrationBuilder.DropColumn(
            name: "HeldAt",
            table: "MarketBalances");

        migrationBuilder.DropColumn(
            name: "HeldBy",
            table: "MarketBalances");

        migrationBuilder.DropColumn(
            name: "HeldReason",
            table: "MarketBalances");
    }
}
