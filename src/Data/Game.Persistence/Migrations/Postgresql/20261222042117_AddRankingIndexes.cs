using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261222042117_AddRankingIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_Players_Level_Experience_Id",
            table: "Players",
            columns: new[] { "Level", "Experience", "Id" },
            descending: new[] { true, true, false });

        migrationBuilder.CreateIndex(
            name: "IX_Guilds_Level_Experience_Id",
            table: "Guilds",
            columns: new[] { "Level", "Experience", "Id" },
            descending: new[] { true, true, false });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Players_Level_Experience_Id",
            table: "Players");

        migrationBuilder.DropIndex(
            name: "IX_Guilds_Level_Experience_Id",
            table: "Guilds");
    }
}
