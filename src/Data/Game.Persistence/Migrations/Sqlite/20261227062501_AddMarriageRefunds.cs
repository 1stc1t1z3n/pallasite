using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261227062501_AddMarriageRefunds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<uint>(
            name: "AskerId",
            table: "Marriages",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0u);

        migrationBuilder.AddColumn<long>(
            name: "PaidYang",
            table: "Marriages",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.CreateTable(
            name: "MarriageRefunds",
            columns: table => new
            {
                Id = table.Column<uint>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                PlayerId = table.Column<uint>(type: "INTEGER", nullable: false),
                Yang = table.Column<long>(type: "INTEGER", nullable: false),
                Ring = table.Column<bool>(type: "INTEGER", nullable: false),
                FromDeletion = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MarriageRefunds", x => x.Id);
                table.ForeignKey(
                    name: "FK_MarriageRefunds_Players_PlayerId",
                    column: x => x.PlayerId,
                    principalTable: "Players",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MarriageRefunds_PlayerId",
            table: "MarriageRefunds",
            column: "PlayerId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MarriageRefunds");

        migrationBuilder.DropColumn(
            name: "AskerId",
            table: "Marriages");

        migrationBuilder.DropColumn(
            name: "PaidYang",
            table: "Marriages");
    }
}
