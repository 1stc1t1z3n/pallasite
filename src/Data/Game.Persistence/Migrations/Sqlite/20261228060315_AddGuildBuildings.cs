using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261228060315_AddGuildBuildings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GuildBuildings",
            columns: table => new
            {
                Id = table.Column<uint>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                PlotId = table.Column<uint>(type: "INTEGER", nullable: false),
                Number = table.Column<uint>(type: "INTEGER", nullable: false),
                X = table.Column<int>(type: "INTEGER", nullable: false),
                Y = table.Column<int>(type: "INTEGER", nullable: false),
                Turn = table.Column<int>(type: "INTEGER", nullable: false),
                Level = table.Column<int>(type: "INTEGER", nullable: false),
                Ore = table.Column<uint>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GuildBuildings", x => x.Id);
                table.ForeignKey(
                    name: "FK_GuildBuildings_GuildLands_PlotId",
                    column: x => x.PlotId,
                    principalTable: "GuildLands",
                    principalColumn: "PlotId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_GuildBuildings_PlotId",
            table: "GuildBuildings",
            column: "PlotId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GuildBuildings");
    }
}
