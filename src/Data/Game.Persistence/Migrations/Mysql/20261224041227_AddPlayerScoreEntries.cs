using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261224041227_AddPlayerScoreEntries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PlayerScoreEntries",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                Feature = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                    .Annotation("MySql:CharSet", "utf8mb4"),
                List = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                    .Annotation("MySql:CharSet", "utf8mb4"),
                PlayerId = table.Column<uint>(type: "int unsigned", nullable: false),
                OtherId = table.Column<uint>(type: "int unsigned", nullable: false),
                At = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                Points = table.Column<int>(type: "int", nullable: false),
                Outcome = table.Column<byte>(type: "tinyint unsigned", nullable: false)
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
            })
            .Annotation("MySql:CharSet", "utf8mb4");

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
