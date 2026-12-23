using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261223104056_CharacterSlots : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte>(
            name: "Slot",
            table: "Players",
            type: "INTEGER",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.UpdateData(
            table: "Players",
            keyColumn: "Id",
            keyValue: 1u,
            column: "Slot",
            value: (byte)0);

        // the characters there are keep the order they had on the select screen (by id), one account at a time
        migrationBuilder.Sql("UPDATE Players SET Slot = (SELECT COUNT(*) FROM Players AS o WHERE o.AccountId = Players.AccountId AND o.Id < Players.Id)");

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
