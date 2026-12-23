using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261223085306_AddPlayerHorse : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "HorseHealth",
            table: "Players",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<byte>(
            name: "HorseLevel",
            table: "Players",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<string>(
            name: "HorseName",
            table: "Players",
            type: "character varying(24)",
            maxLength: 24,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "HorseNameUntil",
            table: "Players",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "HorseOutSeconds",
            table: "Players",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "HorseOutSince",
            table: "Players",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "HorseStamina",
            table: "Players",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "HorseStaminaAt",
            table: "Players",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "HorseTestDay",
            table: "Players",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.UpdateData(
            table: "Players",
            keyColumn: "Id",
            keyValue: 1L,
            columns: new[] { "HorseHealth", "HorseLevel", "HorseName", "HorseNameUntil", "HorseOutSeconds", "HorseOutSince", "HorseStamina", "HorseStaminaAt", "HorseTestDay" },
            values: new object[] { 0, (byte)0, null, null, 0, null, 0, null, null });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "HorseHealth",
            table: "Players");

        migrationBuilder.DropColumn(
            name: "HorseLevel",
            table: "Players");

        migrationBuilder.DropColumn(
            name: "HorseName",
            table: "Players");

        migrationBuilder.DropColumn(
            name: "HorseNameUntil",
            table: "Players");

        migrationBuilder.DropColumn(
            name: "HorseOutSeconds",
            table: "Players");

        migrationBuilder.DropColumn(
            name: "HorseOutSince",
            table: "Players");

        migrationBuilder.DropColumn(
            name: "HorseStamina",
            table: "Players");

        migrationBuilder.DropColumn(
            name: "HorseStaminaAt",
            table: "Players");

        migrationBuilder.DropColumn(
            name: "HorseTestDay",
            table: "Players");
    }
}
