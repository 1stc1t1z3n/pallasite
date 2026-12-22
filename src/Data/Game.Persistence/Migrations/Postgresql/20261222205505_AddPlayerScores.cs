using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261222205505_AddPlayerScores : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PlayerScores",
            columns: table => new
            {
                Feature = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                List = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                PlayerId = table.Column<long>(type: "bigint", nullable: false),
                Value = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PlayerScores", x => new { x.Feature, x.List, x.PlayerId });
                table.ForeignKey(
                    name: "FK_PlayerScores_Players_PlayerId",
                    column: x => x.PlayerId,
                    principalTable: "Players",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PlayerScores_Feature_List_Value_PlayerId",
            table: "PlayerScores",
            columns: new[] { "Feature", "List", "Value", "PlayerId" },
            descending: new[] { false, false, true, false });

        migrationBuilder.CreateIndex(
            name: "IX_PlayerScores_PlayerId",
            table: "PlayerScores",
            column: "PlayerId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PlayerScores");
    }
}
