using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261228092022_AddGuildSymbols : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GuildSymbols",
            columns: table => new
            {
                GuildId = table.Column<long>(type: "bigint", nullable: false),
                Image = table.Column<byte[]>(type: "bytea", maxLength: 32768, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GuildSymbols", x => x.GuildId);
                table.ForeignKey(
                    name: "FK_GuildSymbols_Guilds_GuildId",
                    column: x => x.GuildId,
                    principalTable: "Guilds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GuildSymbols");
    }
}
