using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261222014513_AddAccountStorage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AccountStorages",
            columns: table => new
            {
                AccountId = table.Column<Guid>(type: "char(36)", nullable: false),
                PasswordHash = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                Pages = table.Column<byte>(type: "tinyint unsigned", nullable: false),
                FailedTries = table.Column<int>(type: "int", nullable: false),
                LockedUntil = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountStorages", x => x.AccountId);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.CreateTable(
            name: "StorageItems",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "char(36)", nullable: false),
                AccountId = table.Column<Guid>(type: "char(36)", nullable: false),
                Position = table.Column<uint>(type: "int unsigned", nullable: false),
                ItemId = table.Column<uint>(type: "int unsigned", nullable: false),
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
                CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StorageItems", x => x.Id);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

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
