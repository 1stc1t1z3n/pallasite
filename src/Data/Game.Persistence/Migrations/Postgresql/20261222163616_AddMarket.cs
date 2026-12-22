using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261222163616_AddMarket : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MarketBalances",
            columns: table => new
            {
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                Yang = table.Column<long>(type: "bigint", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MarketBalances", x => x.AccountId);
            });

        migrationBuilder.CreateTable(
            name: "MarketListings",
            columns: table => new
            {
                Number = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                Vnum = table.Column<long>(type: "bigint", nullable: false),
                Count = table.Column<byte>(type: "smallint", nullable: false),
                Socket0 = table.Column<int>(type: "integer", nullable: false),
                Socket1 = table.Column<int>(type: "integer", nullable: false),
                Socket2 = table.Column<int>(type: "integer", nullable: false),
                AttrType0 = table.Column<byte>(type: "smallint", nullable: false),
                AttrValue0 = table.Column<short>(type: "smallint", nullable: false),
                AttrType1 = table.Column<byte>(type: "smallint", nullable: false),
                AttrValue1 = table.Column<short>(type: "smallint", nullable: false),
                AttrType2 = table.Column<byte>(type: "smallint", nullable: false),
                AttrValue2 = table.Column<short>(type: "smallint", nullable: false),
                AttrType3 = table.Column<byte>(type: "smallint", nullable: false),
                AttrValue3 = table.Column<short>(type: "smallint", nullable: false),
                AttrType4 = table.Column<byte>(type: "smallint", nullable: false),
                AttrValue4 = table.Column<short>(type: "smallint", nullable: false),
                AttrType5 = table.Column<byte>(type: "smallint", nullable: false),
                AttrValue5 = table.Column<short>(type: "smallint", nullable: false),
                AttrType6 = table.Column<byte>(type: "smallint", nullable: false),
                AttrValue6 = table.Column<short>(type: "smallint", nullable: false),
                Price = table.Column<long>(type: "bigint", nullable: false),
                ListingFee = table.Column<long>(type: "bigint", nullable: false),
                SellerAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                SellerPlayerId = table.Column<long>(type: "bigint", nullable: false),
                SellerName = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                VisibleAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                EndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                State = table.Column<byte>(type: "smallint", nullable: false),
                HeldBy = table.Column<Guid>(type: "uuid", nullable: true),
                HeldUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                OwnerAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                BoxReason = table.Column<byte>(type: "smallint", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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
