using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261222220732_AddMarketLimits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Announced",
            table: "MarketListings",
            type: "tinyint(1)",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "Frozen",
            table: "MarketBalances",
            type: "tinyint(1)",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "HeldAt",
            table: "MarketBalances",
            type: "datetime(6)",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "HeldBy",
            table: "MarketBalances",
            type: "char(36)",
            nullable: true,
            collation: "ascii_general_ci");

        migrationBuilder.AddColumn<string>(
            name: "HeldReason",
            table: "MarketBalances",
            type: "varchar(255)",
            maxLength: 255,
            nullable: true)
            .Annotation("MySql:CharSet", "utf8mb4");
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
