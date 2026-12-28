using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261228060318_AddGuildBuildings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GuildBuildings",
            columns: table => new
            {
                Id = table.Column<uint>(type: "int unsigned", nullable: false)
                    .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                PlotId = table.Column<uint>(type: "int unsigned", nullable: false),
                Number = table.Column<uint>(type: "int unsigned", nullable: false),
                X = table.Column<int>(type: "int", nullable: false),
                Y = table.Column<int>(type: "int", nullable: false),
                Turn = table.Column<int>(type: "int", nullable: false),
                Level = table.Column<int>(type: "int", nullable: false),
                Ore = table.Column<uint>(type: "int unsigned", nullable: false)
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
            })
            .Annotation("MySql:CharSet", "utf8mb4");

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
