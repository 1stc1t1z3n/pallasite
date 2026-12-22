using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261222013256_AddFriends : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte>(
            name: "BlockMode",
            table: "Players",
            type: "tinyint unsigned",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.CreateTable(
            name: "PlayerFriends",
            columns: table => new
            {
                PlayerId = table.Column<uint>(type: "int unsigned", nullable: false),
                FriendId = table.Column<uint>(type: "int unsigned", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PlayerFriends", x => new { x.PlayerId, x.FriendId });
                table.ForeignKey(
                    name: "FK_PlayerFriends_Players_FriendId",
                    column: x => x.FriendId,
                    principalTable: "Players",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_PlayerFriends_Players_PlayerId",
                    column: x => x.PlayerId,
                    principalTable: "Players",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            })
            .Annotation("MySql:CharSet", "utf8mb4");

        migrationBuilder.UpdateData(
            table: "Players",
            keyColumn: "Id",
            keyValue: 1u,
            column: "BlockMode",
            value: (byte)0);

        migrationBuilder.CreateIndex(
            name: "IX_PlayerFriends_FriendId",
            table: "PlayerFriends",
            column: "FriendId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PlayerFriends");

        migrationBuilder.DropColumn(
            name: "BlockMode",
            table: "Players");
    }
}
