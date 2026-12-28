using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261228071004_AddGuildMoneyMoves : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GuildMoneyMoves",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                GuildId = table.Column<uint>(type: "int unsigned", nullable: false),
                PlayerId = table.Column<uint>(type: "int unsigned", nullable: false),
                Amount = table.Column<long>(type: "bigint", nullable: false),
                At = table.Column<DateTime>(type: "datetime(6)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GuildMoneyMoves", x => x.Id);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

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
