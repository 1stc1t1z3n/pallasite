using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261228090541_AddGuildMarks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GuildMarks",
            columns: table => new
            {
                GuildId = table.Column<uint>(type: "int unsigned", nullable: false),
                Number = table.Column<int>(type: "int", nullable: false),
                Picture = table.Column<byte[]>(type: "varbinary(768)", maxLength: 768, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GuildMarks", x => x.GuildId);
                table.ForeignKey(
                    name: "FK_GuildMarks_Guilds_GuildId",
                    column: x => x.GuildId,
                    principalTable: "Guilds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.CreateIndex(
            name: "IX_GuildMarks_Number",
            table: "GuildMarks",
            column: "Number",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GuildMarks");
    }
}
