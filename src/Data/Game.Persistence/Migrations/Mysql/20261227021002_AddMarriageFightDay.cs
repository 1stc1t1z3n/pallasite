using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261227021002_AddMarriageFightDay : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "FightDay",
            table: "Marriages",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<long>(
            name: "FightDayUnits",
            table: "Marriages",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "FightDay",
            table: "Marriages");

        migrationBuilder.DropColumn(
            name: "FightDayUnits",
            table: "Marriages");
    }
}
