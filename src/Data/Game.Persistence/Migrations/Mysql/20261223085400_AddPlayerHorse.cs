using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261223085400_AddPlayerHorse : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "HorseHealth",
            table: "Players",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<byte>(
            name: "HorseLevel",
            table: "Players",
            type: "tinyint unsigned",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<string>(
            name: "HorseName",
            table: "Players",
            type: "varchar(24)",
            maxLength: 24,
            nullable: true)
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.AddColumn<DateTime>(
            name: "HorseNameUntil",
            table: "Players",
            type: "datetime(6)",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "HorseOutSeconds",
            table: "Players",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "HorseOutSince",
            table: "Players",
            type: "datetime(6)",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "HorseStamina",
            table: "Players",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "HorseStaminaAt",
            table: "Players",
            type: "datetime(6)",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "HorseTestDay",
            table: "Players",
            type: "datetime(6)",
            nullable: true);

        migrationBuilder.UpdateData(
            table: "Players",
            keyColumn: "Id",
            keyValue: 1u,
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
