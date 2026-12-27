using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261226214634_AddMarriages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Marriages",
            columns: table => new
            {
                Id = table.Column<uint>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                LowPlayerId = table.Column<uint>(type: "INTEGER", nullable: false),
                HighPlayerId = table.Column<uint>(type: "INTEGER", nullable: false),
                State = table.Column<byte>(type: "INTEGER", nullable: false),
                EngagedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                MarriedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                CeremonyUntil = table.Column<DateTime>(type: "TEXT", nullable: true),
                FightUnits = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Marriages", x => x.Id);
                table.ForeignKey(
                    name: "FK_Marriages_Players_HighPlayerId",
                    column: x => x.HighPlayerId,
                    principalTable: "Players",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Marriages_Players_LowPlayerId",
                    column: x => x.LowPlayerId,
                    principalTable: "Players",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Marriages_HighPlayerId",
            table: "Marriages",
            column: "HighPlayerId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Marriages_LowPlayerId",
            table: "Marriages",
            column: "LowPlayerId",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Marriages");
    }
}
