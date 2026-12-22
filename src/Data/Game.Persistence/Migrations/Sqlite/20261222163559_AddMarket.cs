using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261222163559_AddMarket : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MarketBalances",
            columns: table => new
            {
                AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                Yang = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MarketBalances", x => x.AccountId);
            });

        migrationBuilder.CreateTable(
            name: "MarketListings",
            columns: table => new
            {
                Number = table.Column<uint>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                Vnum = table.Column<uint>(type: "INTEGER", nullable: false),
                Count = table.Column<byte>(type: "INTEGER", nullable: false),
                Socket0 = table.Column<int>(type: "INTEGER", nullable: false),
                Socket1 = table.Column<int>(type: "INTEGER", nullable: false),
                Socket2 = table.Column<int>(type: "INTEGER", nullable: false),
                AttrType0 = table.Column<byte>(type: "INTEGER", nullable: false),
                AttrValue0 = table.Column<short>(type: "INTEGER", nullable: false),
                AttrType1 = table.Column<byte>(type: "INTEGER", nullable: false),
                AttrValue1 = table.Column<short>(type: "INTEGER", nullable: false),
                AttrType2 = table.Column<byte>(type: "INTEGER", nullable: false),
                AttrValue2 = table.Column<short>(type: "INTEGER", nullable: false),
                AttrType3 = table.Column<byte>(type: "INTEGER", nullable: false),
                AttrValue3 = table.Column<short>(type: "INTEGER", nullable: false),
                AttrType4 = table.Column<byte>(type: "INTEGER", nullable: false),
                AttrValue4 = table.Column<short>(type: "INTEGER", nullable: false),
                AttrType5 = table.Column<byte>(type: "INTEGER", nullable: false),
                AttrValue5 = table.Column<short>(type: "INTEGER", nullable: false),
                AttrType6 = table.Column<byte>(type: "INTEGER", nullable: false),
                AttrValue6 = table.Column<short>(type: "INTEGER", nullable: false),
                Price = table.Column<long>(type: "INTEGER", nullable: false),
                ListingFee = table.Column<long>(type: "INTEGER", nullable: false),
                SellerAccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                SellerPlayerId = table.Column<uint>(type: "INTEGER", nullable: false),
                SellerName = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                VisibleAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                EndsAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                State = table.Column<byte>(type: "INTEGER", nullable: false),
                HeldBy = table.Column<Guid>(type: "TEXT", nullable: true),
                HeldUntil = table.Column<DateTime>(type: "TEXT", nullable: true),
                OwnerAccountId = table.Column<Guid>(type: "TEXT", nullable: true),
                BoxReason = table.Column<byte>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MarketListings", x => x.Number);
            });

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
