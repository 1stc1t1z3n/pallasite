using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261222165200_AddMarketSales : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "HolderAccountId",
            table: "MarketListings",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "MarketSales",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Vnum = table.Column<long>(type: "bigint", nullable: false),
                Count = table.Column<byte>(type: "smallint", nullable: false),
                Price = table.Column<long>(type: "bigint", nullable: false),
                Fee = table.Column<long>(type: "bigint", nullable: false),
                SellerAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                BuyerAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                Source = table.Column<byte>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MarketSales", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "MarketTakes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                Yang = table.Column<long>(type: "bigint", nullable: false),
                EndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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
