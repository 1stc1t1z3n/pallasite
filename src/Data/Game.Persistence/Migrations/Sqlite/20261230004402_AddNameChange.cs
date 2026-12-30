using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261230004402_AddNameChange : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "MustChangeName",
            table: "Players",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "NameChangedAt",
            table: "Players",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "PlayerNameChanges",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                PlayerId = table.Column<uint>(type: "INTEGER", nullable: false),
                AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                OldName = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                OldNameKey = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                NewName = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                At = table.Column<DateTime>(type: "TEXT", nullable: false),
                ReservedUntil = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PlayerNameChanges", x => x.Id);
            });

        migrationBuilder.UpdateData(
            table: "Players",
            keyColumn: "Id",
            keyValue: 1u,
            columns: new[] { "MustChangeName", "NameChangedAt" },
            values: new object[] { false, null });

        migrationBuilder.CreateIndex(
            name: "IX_PlayerNameChanges_OldNameKey",
            table: "PlayerNameChanges",
            column: "OldNameKey");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PlayerNameChanges");

        // SQLite's own DROP COLUMN: EF's DropColumn rebuilds the table, and the rebuild loses the lower(Name) index
        // that is SQL, not in the model (UniqueNamesIgnoreCase)
        migrationBuilder.Sql("ALTER TABLE \"Players\" DROP COLUMN \"MustChangeName\"");
        migrationBuilder.Sql("ALTER TABLE \"Players\" DROP COLUMN \"NameChangedAt\"");
    }
}
