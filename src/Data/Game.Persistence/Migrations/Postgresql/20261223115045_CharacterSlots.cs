using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261223115045_CharacterSlots : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte>(
            name: "Shape",
            table: "Players",
            type: "smallint",
            nullable: false,
            defaultValue: (byte)0);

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
            columns: new[] { "Shape", "Slot" },
            values: new object[] { (byte)0, (byte)0 });

        // the characters there are keep the order they had on the select screen (by id), one account at a time: one pass with a window, no count per row
        migrationBuilder.Sql("UPDATE \"Players\" AS p SET \"Slot\" = o.n FROM (SELECT \"Id\", ROW_NUMBER() OVER (PARTITION BY \"AccountId\" ORDER BY \"Id\") - 1 AS n FROM \"Players\") AS o WHERE o.\"Id\" = p.\"Id\"");
        // the shape chosen at the create, where the body column still holds it (no armour worn at the last save)
        migrationBuilder.Sql("UPDATE \"Players\" SET \"Shape\" = 1 WHERE \"BodyPart\" = 1");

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
            name: "Shape",
            table: "Players");

        migrationBuilder.DropColumn(
            name: "Slot",
            table: "Players");
    }
}
