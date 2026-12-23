using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261223104107_CharacterSlots : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte>(
            name: "Slot",
            table: "Players",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.UpdateData(
            table: "Players",
            keyColumn: "Id",
            keyValue: 1L,
            column: "Slot",
            value: (byte)0);

        // the characters there are keep the order they had on the select screen (by id), one account at a time
        migrationBuilder.Sql("UPDATE \"Players\" AS p SET \"Slot\" = (SELECT COUNT(*) FROM \"Players\" AS o WHERE o.\"AccountId\" = p.\"AccountId\" AND o.\"Id\" < p.\"Id\")");

        migrationBuilder.CreateIndex(
            name: "IX_Players_AccountId_Slot",
            table: "Players",
            columns: new[] { "AccountId", "Slot" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Players_AccountId_Slot",
            table: "Players");

        migrationBuilder.DropColumn(
            name: "Slot",
            table: "Players");
    }
}
