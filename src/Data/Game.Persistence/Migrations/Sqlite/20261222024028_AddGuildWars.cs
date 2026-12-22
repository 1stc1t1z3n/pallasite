using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261222024028_AddGuildWars : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<uint>(
            name: "Draws",
            table: "Guilds",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0u);

        migrationBuilder.AddColumn<int>(
            name: "LadderPoints",
            table: "Guilds",
            type: "INTEGER",
            nullable: false,
            defaultValue: 1000);

        migrationBuilder.AddColumn<uint>(
            name: "Losses",
            table: "Guilds",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0u);

        migrationBuilder.AddColumn<uint>(
            name: "Wins",
            table: "Guilds",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0u);

        migrationBuilder.CreateTable(
            name: "GuildWars",
            columns: table => new
            {
                Id = table.Column<uint>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                GuildAId = table.Column<uint>(type: "INTEGER", nullable: false),
                GuildBId = table.Column<uint>(type: "INTEGER", nullable: false),
                DeclaredBy = table.Column<uint>(type: "INTEGER", nullable: false),
                Type = table.Column<byte>(type: "INTEGER", nullable: false),
                Status = table.Column<byte>(type: "INTEGER", nullable: false),
                DeclaredAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                StartsAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                EndsAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                EndedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                ScoreA = table.Column<int>(type: "INTEGER", nullable: false),
                ScoreB = table.Column<int>(type: "INTEGER", nullable: false),
                WinnerId = table.Column<uint>(type: "INTEGER", nullable: true)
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
            });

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
