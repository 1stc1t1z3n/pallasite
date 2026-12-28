using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261228071058_AddGuildMoneyMoves : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GuildMoneyMoves",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                GuildId = table.Column<long>(type: "bigint", nullable: false),
                PlayerId = table.Column<long>(type: "bigint", nullable: false),
                Amount = table.Column<long>(type: "bigint", nullable: false),
                At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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
