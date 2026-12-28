using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261228182002_AddPlayerShopPrices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PlayerShopPrices",
            columns: table => new
            {
                PlayerId = table.Column<uint>(type: "int unsigned", nullable: false),
                ItemId = table.Column<uint>(type: "int unsigned", nullable: false),
                Place = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                Price = table.Column<uint>(type: "int unsigned", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PlayerShopPrices", x => new { x.PlayerId, x.ItemId });
                table.ForeignKey(
                    name: "FK_PlayerShopPrices_Players_PlayerId",
                    column: x => x.PlayerId,
                    principalTable: "Players",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            })
            .Annotation("MySql:CharSet", "utf8mb4");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PlayerShopPrices");
    }
}
