using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261227062607_AddMarriageRefunds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "AskerId",
            table: "Marriages",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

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
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                PlayerId = table.Column<long>(type: "bigint", nullable: false),
                Yang = table.Column<long>(type: "bigint", nullable: false),
                Ring = table.Column<bool>(type: "boolean", nullable: false),
                FromDeletion = table.Column<bool>(type: "boolean", nullable: false)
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
