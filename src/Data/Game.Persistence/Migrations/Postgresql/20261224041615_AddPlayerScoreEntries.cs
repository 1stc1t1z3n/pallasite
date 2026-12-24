using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261224041615_AddPlayerScoreEntries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PlayerScoreEntries",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                Feature = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                List = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                PlayerId = table.Column<long>(type: "bigint", nullable: false),
                OtherId = table.Column<long>(type: "bigint", nullable: false),
                At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Points = table.Column<int>(type: "integer", nullable: false),
                Outcome = table.Column<byte>(type: "smallint", nullable: false)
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
