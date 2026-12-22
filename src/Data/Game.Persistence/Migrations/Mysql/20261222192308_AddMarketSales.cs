using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261222192308_AddMarketSales : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "HolderAccountId",
            table: "MarketListings",
            type: "char(36)",
            nullable: true,
            collation: "ascii_general_ci");

        migrationBuilder.CreateTable(
            name: "MarketSales",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                At = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                Vnum = table.Column<uint>(type: "int unsigned", nullable: false),
                Count = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                Price = table.Column<long>(type: "bigint", nullable: false),
                Fee = table.Column<long>(type: "bigint", nullable: false),
                SellerAccountId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                BuyerAccountId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                Source = table.Column<byte>(type: "tinyint unsigned", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MarketSales", x => x.Id);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.CreateTable(
            name: "MarketTakes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                AccountId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                Yang = table.Column<long>(type: "bigint", nullable: false),
                EndsAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MarketTakes", x => x.Id);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.CreateIndex(
            name: "IX_MarketSales_Vnum_At",
            table: "MarketSales",
            columns: new[] { "Vnum", "At" });

        migrationBuilder.CreateIndex(
            name: "IX_MarketTakes_AccountId",
            table: "MarketTakes",
            column: "AccountId");

        migrationBuilder.CreateIndex(
            name: "IX_MarketTakes_EndsAt",
            table: "MarketTakes",
            column: "EndsAt");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MarketSales");

        migrationBuilder.DropTable(
            name: "MarketTakes");

        migrationBuilder.DropColumn(
            name: "HolderAccountId",
            table: "MarketListings");
    }
}
