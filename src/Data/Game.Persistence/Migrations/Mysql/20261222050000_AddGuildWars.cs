using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261222050000_AddGuildWars : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<uint>(
            name: "Draws",
            table: "Guilds",
            type: "int unsigned",
            nullable: false,
            defaultValue: 0u);

        migrationBuilder.AddColumn<int>(
            name: "LadderPoints",
            table: "Guilds",
            type: "int",
            nullable: false,
            defaultValue: 1000);

        migrationBuilder.AddColumn<uint>(
            name: "Losses",
            table: "Guilds",
            type: "int unsigned",
            nullable: false,
            defaultValue: 0u);

        migrationBuilder.AddColumn<uint>(
            name: "Wins",
            table: "Guilds",
            type: "int unsigned",
            nullable: false,
            defaultValue: 0u);

        migrationBuilder.CreateTable(
            name: "GuildWars",
            columns: table => new
            {
                Id = table.Column<uint>(type: "int unsigned", nullable: false)
                    .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                GuildAId = table.Column<uint>(type: "int unsigned", nullable: false),
                GuildBId = table.Column<uint>(type: "int unsigned", nullable: false),
                DeclaredBy = table.Column<uint>(type: "int unsigned", nullable: false),
                Type = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                Status = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                DeclaredAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                StartsAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                EndsAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                EndedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                ScoreA = table.Column<int>(type: "int", nullable: false),
                ScoreB = table.Column<int>(type: "int", nullable: false),
                WinnerId = table.Column<uint>(type: "int unsigned", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GuildWars", x => x.Id);
                table.ForeignKey(
                    name: "FK_GuildWars_Guilds_GuildAId",
                    column: x => x.GuildAId,
                    principalTable: "Guilds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_GuildWars_Guilds_GuildBId",
                    column: x => x.GuildBId,
                    principalTable: "Guilds",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.CreateIndex(
            name: "IX_GuildWars_GuildAId_GuildBId",
            table: "GuildWars",
            columns: new[] { "GuildAId", "GuildBId" });

        migrationBuilder.CreateIndex(
            name: "IX_GuildWars_GuildBId",
            table: "GuildWars",
            column: "GuildBId");

        migrationBuilder.CreateIndex(
            name: "IX_GuildWars_Status",
            table: "GuildWars",
            column: "Status");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GuildWars");

        migrationBuilder.DropColumn(
            name: "Draws",
            table: "Guilds");

        migrationBuilder.DropColumn(
            name: "LadderPoints",
            table: "Guilds");

        migrationBuilder.DropColumn(
            name: "Losses",
            table: "Guilds");

        migrationBuilder.DropColumn(
            name: "Wins",
            table: "Guilds");
    }
}
