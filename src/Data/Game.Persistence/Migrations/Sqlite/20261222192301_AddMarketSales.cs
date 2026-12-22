using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261222192301_AddMarketSales : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "HolderAccountId",
            table: "MarketListings",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "MarketSales",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                At = table.Column<DateTime>(type: "TEXT", nullable: false),
                Vnum = table.Column<uint>(type: "INTEGER", nullable: false),
                Count = table.Column<byte>(type: "INTEGER", nullable: false),
                Price = table.Column<long>(type: "INTEGER", nullable: false),
                Fee = table.Column<long>(type: "INTEGER", nullable: false),
                SellerAccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                BuyerAccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                Source = table.Column<byte>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MarketSales", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "MarketTakes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                Yang = table.Column<long>(type: "INTEGER", nullable: false),
                EndsAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MarketTakes", x => x.Id);
            });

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
