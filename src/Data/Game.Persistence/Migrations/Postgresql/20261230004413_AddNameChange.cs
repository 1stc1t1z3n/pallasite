using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261230004413_AddNameChange : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "MustChangeName",
            table: "Players",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "NameChangedAt",
            table: "Players",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "PlayerNameChanges",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                PlayerId = table.Column<long>(type: "bigint", nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                OldName = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                OldNameKey = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                NewName = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ReservedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PlayerNameChanges", x => x.Id);
            });

        migrationBuilder.UpdateData(
            table: "Players",
            keyColumn: "Id",
            keyValue: 1L,
            columns: new[] { "MustChangeName", "NameChangedAt" },
            values: new object[] { false, null });

        migrationBuilder.CreateIndex(
            name: "IX_PlayerNameChanges_OldNameKey",
            table: "PlayerNameChanges",
            column: "OldNameKey");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PlayerNameChanges");

        migrationBuilder.DropColumn(
            name: "MustChangeName",
            table: "Players");

        migrationBuilder.DropColumn(
            name: "NameChangedAt",
            table: "Players");
    }
}
