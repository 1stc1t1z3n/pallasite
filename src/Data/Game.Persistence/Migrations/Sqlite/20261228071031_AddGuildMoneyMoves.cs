using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261228071031_AddGuildMoneyMoves : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GuildMoneyMoves",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                GuildId = table.Column<uint>(type: "INTEGER", nullable: false),
                PlayerId = table.Column<uint>(type: "INTEGER", nullable: false),
                Amount = table.Column<long>(type: "INTEGER", nullable: false),
                At = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GuildMoneyMoves", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_GuildMoneyMoves_GuildId_At",
            table: "GuildMoneyMoves",
            columns: new[] { "GuildId", "At" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GuildMoneyMoves");
    }
}
