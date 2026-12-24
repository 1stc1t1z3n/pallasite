using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261224041459_AddPlayerScoreEntries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PlayerScoreEntries",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Feature = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                List = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                PlayerId = table.Column<uint>(type: "INTEGER", nullable: false),
                OtherId = table.Column<uint>(type: "INTEGER", nullable: false),
                At = table.Column<DateTime>(type: "TEXT", nullable: false),
                Points = table.Column<int>(type: "INTEGER", nullable: false),
                Outcome = table.Column<byte>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PlayerScoreEntries", x => x.Id);
                table.ForeignKey(
                    name: "FK_PlayerScoreEntries_Players_PlayerId",
                    column: x => x.PlayerId,
                    principalTable: "Players",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PlayerScoreEntries_Feature_List_PlayerId_Id",
            table: "PlayerScoreEntries",
            columns: new[] { "Feature", "List", "PlayerId", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_PlayerScoreEntries_PlayerId",
            table: "PlayerScoreEntries",
            column: "PlayerId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PlayerScoreEntries");
    }
}
