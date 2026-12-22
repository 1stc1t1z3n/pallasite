using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261222052753_AddStorageCellIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_StorageItems_AccountId_Position",
            table: "StorageItems");

        // An item that shares its cell with an older one is parked at a cell outside the grid (1,000,001 and up, one for each such item of
        // the account) instead of failing the migration: nothing is deleted, the window does not show it (it does not fit the grid), and a
        // GM puts it back in a free cell with an UPDATE. The oldest item of each cell keeps it.
        migrationBuilder.Sql(
            """
            UPDATE "StorageItems" SET "Position" = (
                SELECT 1000000 + d.seq FROM (
                    SELECT "Id", ROW_NUMBER() OVER (PARTITION BY "AccountId" ORDER BY "CreatedAt", "Id") AS seq FROM "StorageItems") d
                WHERE d."Id" = "StorageItems"."Id")
            WHERE "Id" IN (
                SELECT "Id" FROM (
                    SELECT "Id", ROW_NUMBER() OVER (PARTITION BY "AccountId", "Position" ORDER BY "CreatedAt", "Id") AS rn FROM "StorageItems") e
                WHERE e.rn > 1)
            """);

        migrationBuilder.CreateIndex(
            name: "IX_StorageItems_AccountId_Position",
            table: "StorageItems",
            columns: new[] { "AccountId", "Position" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_StorageItems_AccountId_Position",
            table: "StorageItems");

        migrationBuilder.CreateIndex(
            name: "IX_StorageItems_AccountId_Position",
            table: "StorageItems",
            columns: new[] { "AccountId", "Position" });
    }
}
