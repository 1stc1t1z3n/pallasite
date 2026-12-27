using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261227062543_AddMarriageRefunds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<uint>(
            name: "AskerId",
            table: "Marriages",
            type: "int unsigned",
            nullable: false,
            defaultValue: 0u);

        migrationBuilder.AddColumn<long>(
            name: "PaidYang",
            table: "Marriages",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.CreateTable(
            name: "MarriageRefunds",
            columns: table => new
            {
                Id = table.Column<uint>(type: "int unsigned", nullable: false)
                    .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                PlayerId = table.Column<uint>(type: "int unsigned", nullable: false),
                Yang = table.Column<long>(type: "bigint", nullable: false),
                Ring = table.Column<bool>(type: "tinyint(1)", nullable: false),
                FromDeletion = table.Column<bool>(type: "tinyint(1)", nullable: false)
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
            })
            .Annotation("MySql:CharSet", "utf8mb4");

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
