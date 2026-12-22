using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261222050000_AddGuildWars : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "Draws",
            table: "Guilds",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<int>(
            name: "LadderPoints",
            table: "Guilds",
            type: "integer",
            nullable: false,
            defaultValue: 1000);

        migrationBuilder.AddColumn<long>(
            name: "Losses",
            table: "Guilds",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<long>(
            name: "Wins",
            table: "Guilds",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.CreateTable(
            name: "GuildWars",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                GuildAId = table.Column<long>(type: "bigint", nullable: false),
                GuildBId = table.Column<long>(type: "bigint", nullable: false),
                DeclaredBy = table.Column<long>(type: "bigint", nullable: false),
                Type = table.Column<byte>(type: "smallint", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                DeclaredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                StartsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EndedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ScoreA = table.Column<int>(type: "integer", nullable: false),
                ScoreB = table.Column<int>(type: "integer", nullable: false),
                WinnerId = table.Column<long>(type: "bigint", nullable: true)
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
