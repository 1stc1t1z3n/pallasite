using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261228085532_AddGuildAltarStep : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte>(
            name: "AltarStepLevel",
            table: "Guilds",
            type: "INTEGER",
            nullable: false,
            defaultValue: (byte)0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // SQLite's own DROP COLUMN: EF's DropColumn rebuilds the table, and the rebuild loses the lower(Name) index
        // that is SQL, not in the model (UniqueNamesIgnoreCase)
        migrationBuilder.Sql("ALTER TABLE \"Guilds\" DROP COLUMN \"AltarStepLevel\"");
    }
}
