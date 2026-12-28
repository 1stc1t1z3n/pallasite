using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261228041910_AddGuildLands : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GuildLands",
            columns: table => new
            {
                PlotId = table.Column<uint>(type: "int unsigned", nullable: false),
                GuildId = table.Column<uint>(type: "int unsigned", nullable: false),
                BoughtAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                LastLoginAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                IdleDays = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GuildLands", x => x.PlotId);
                table.ForeignKey(
                    name: "FK_GuildLands_Guilds_GuildId",
                    column: x => x.GuildId,
                    principalTable: "Guilds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.CreateIndex(
            name: "IX_GuildLands_GuildId",
            table: "GuildLands",
            column: "GuildId",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GuildLands");
    }
}
