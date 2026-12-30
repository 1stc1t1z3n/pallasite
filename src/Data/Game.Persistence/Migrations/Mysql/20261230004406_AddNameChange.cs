using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261230004406_AddNameChange : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "MustChangeName",
            table: "Players",
            type: "tinyint(1)",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTime>(
            name: "NameChangedAt",
            table: "Players",
            type: "datetime(6)",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "PlayerNameChanges",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                PlayerId = table.Column<uint>(type: "int unsigned", nullable: false),
                AccountId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                OldName = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false)
                    .Annotation("MySql:CharSet", "utf8mb4"),
                OldNameKey = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false)
                    .Annotation("MySql:CharSet", "utf8mb4"),
                NewName = table.Column<string>(type: "varchar(24)", maxLength: 24, nullable: false)
                    .Annotation("MySql:CharSet", "utf8mb4"),
                At = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                ReservedUntil = table.Column<DateTime>(type: "datetime(6)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PlayerNameChanges", x => x.Id);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.UpdateData(
            table: "Players",
            keyColumn: "Id",
            keyValue: 1u,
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
