using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261222163606_AddMarket : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MarketBalances",
            columns: table => new
            {
                AccountId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                Yang = table.Column<long>(type: "bigint", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MarketBalances", x => x.AccountId);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.CreateTable(
            name: "MarketListings",
            columns: table => new
            {
                Number = table.Column<uint>(type: "int unsigned", nullable: false)
                    .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                ItemId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                Vnum = table.Column<uint>(type: "int unsigned", nullable: false),
                Count = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                Socket0 = table.Column<int>(type: "int", nullable: false),
                Socket1 = table.Column<int>(type: "int", nullable: false),
                Socket2 = table.Column<int>(type: "int", nullable: false),
                AttrType0 = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                AttrValue0 = table.Column<short>(type: "smallint", nullable: false),
                AttrType1 = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                AttrValue1 = table.Column<short>(type: "smallint", nullable: false),
                AttrType2 = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                AttrValue2 = table.Column<short>(type: "smallint", nullable: false),
                AttrType3 = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                AttrValue3 = table.Column<short>(type: "smallint", nullable: false),
                AttrType4 = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                AttrValue4 = table.Column<short>(type: "smallint", nullable: false),
                AttrType5 = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                AttrValue5 = table.Column<short>(type: "smallint", nullable: false),
                AttrType6 = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                AttrValue6 = table.Column<short>(type: "smallint", nullable: false),
                Price = table.Column<long>(type: "bigint", nullable: false),
                ListingFee = table.Column<long>(type: "bigint", nullable: false),
                SellerAccountId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                SellerPlayerId = table.Column<uint>(type: "int unsigned", nullable: false),
                SellerName = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                    .Annotation("MySql:CharSet", "utf8mb4"),
                VisibleAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                EndsAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                State = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                HeldBy = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_general_ci"),
                HeldUntil = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                OwnerAccountId = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_general_ci"),
                BoxReason = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MarketListings", x => x.Number);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.CreateIndex(
            name: "IX_MarketListings_ItemId",
            table: "MarketListings",
            column: "ItemId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MarketListings_OwnerAccountId",
            table: "MarketListings",
            column: "OwnerAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_MarketListings_SellerAccountId",
            table: "MarketListings",
            column: "SellerAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_MarketListings_State_EndsAt",
            table: "MarketListings",
            columns: new[] { "State", "EndsAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MarketBalances");

        migrationBuilder.DropTable(
            name: "MarketListings");
    }
}
