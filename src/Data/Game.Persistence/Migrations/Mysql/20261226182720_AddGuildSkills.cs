using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Mysql;

/// <inheritdoc />
public partial class _20261226182720_AddGuildSkills : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte>(
            name: "SkillAcceleration",
            table: "Guilds",
            type: "tinyint unsigned",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<byte>(
            name: "SkillArmour",
            table: "Guilds",
            type: "tinyint unsigned",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<byte>(
            name: "SkillBenediction",
            table: "Guilds",
            type: "tinyint unsigned",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<byte>(
            name: "SkillBlood",
            table: "Guilds",
            type: "tinyint unsigned",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<byte>(
            name: "SkillCasting",
            table: "Guilds",
            type: "tinyint unsigned",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<byte>(
            name: "SkillWrath",
            table: "Guilds",
            type: "tinyint unsigned",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<int>(
            name: "Spirit",
            table: "Guilds",
            type: "int",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SkillAcceleration",
            table: "Guilds");

        migrationBuilder.DropColumn(
            name: "SkillArmour",
            table: "Guilds");

        migrationBuilder.DropColumn(
            name: "SkillBenediction",
            table: "Guilds");

        migrationBuilder.DropColumn(
            name: "SkillBlood",
            table: "Guilds");

        migrationBuilder.DropColumn(
            name: "SkillCasting",
            table: "Guilds");

        migrationBuilder.DropColumn(
            name: "SkillWrath",
            table: "Guilds");

        migrationBuilder.DropColumn(
            name: "Spirit",
            table: "Guilds");
    }
}
