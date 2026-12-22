using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Postgresql;

/// <inheritdoc />
public partial class _20261222014522_AddAccountStorage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AccountStorages",
            columns: table => new
            {
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                PasswordHash = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Pages = table.Column<byte>(type: "smallint", nullable: false),
                FailedTries = table.Column<int>(type: "integer", nullable: false),
                LockedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountStorages", x => x.AccountId);
            });

        migrationBuilder.CreateTable(
            name: "StorageItems",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                Position = table.Column<long>(type: "bigint", nullable: false),
                ItemId = table.Column<long>(type: "bigint", nullable: false),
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
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StorageItems", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_StorageItems_AccountId_Position",
            table: "StorageItems",
            columns: new[] { "AccountId", "Position" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AccountStorages");

        migrationBuilder.DropTable(
            name: "StorageItems");
    }
}
