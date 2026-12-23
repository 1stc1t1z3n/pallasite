using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261223085233_AddPlayerHorse : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "HorseHealth",
            table: "Players",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<byte>(
            name: "HorseLevel",
            table: "Players",
            type: "INTEGER",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<string>(
            name: "HorseName",
            table: "Players",
            type: "TEXT",
            maxLength: 24,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "HorseNameUntil",
            table: "Players",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "HorseOutMs",
            table: "Players",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "HorseOutSince",
            table: "Players",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "HorseStamina",
            table: "Players",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "HorseStaminaAt",
            table: "Players",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "HorseTestDay",
            table: "Players",
            type: "TEXT",
            nullable: true);

        migrationBuilder.UpdateData(
            table: "Players",
            keyColumn: "Id",
            keyValue: 1u,
            columns: new[] { "HorseHealth", "HorseLevel", "HorseName", "HorseNameUntil", "HorseOutMs", "HorseOutSince", "HorseStamina", "HorseStaminaAt", "HorseTestDay" },
            values: new object[] { 0, (byte)0, null, null, 0, null, 0, null, null });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // SQLite's own DROP COLUMN: EF's DropColumn rebuilds the table, and the rebuild loses the lower(Name) index
        // that is SQL, not in the model (UniqueNamesIgnoreCase)
        foreach (var column in new[]
                 {
                     "HorseHealth", "HorseLevel", "HorseName", "HorseNameUntil", "HorseOutMs", "HorseOutSince", "HorseStamina",
                     "HorseStaminaAt", "HorseTestDay"
                 })
        {
            migrationBuilder.Sql($"ALTER TABLE \"Players\" DROP COLUMN \"{column}\"");
        }
    }
}
