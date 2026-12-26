using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Game.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261226182708_AddGuildSkills : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte>(
            name: "SkillAcceleration",
            table: "Guilds",
            type: "INTEGER",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<byte>(
            name: "SkillArmour",
            table: "Guilds",
            type: "INTEGER",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<byte>(
            name: "SkillBenediction",
            table: "Guilds",
            type: "INTEGER",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<byte>(
            name: "SkillBlood",
            table: "Guilds",
            type: "INTEGER",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<byte>(
            name: "SkillCasting",
            table: "Guilds",
            type: "INTEGER",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<byte>(
            name: "SkillWrath",
            table: "Guilds",
            type: "INTEGER",
            nullable: false,
            defaultValue: (byte)0);

        migrationBuilder.AddColumn<int>(
            name: "Spirit",
            table: "Guilds",
            type: "INTEGER",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // SQLite's own DROP COLUMN: EF's DropColumn rebuilds the table, and the rebuild loses the lower(Name) index
        // that is SQL, not in the model (UniqueNamesIgnoreCase)
        foreach (var column in new[] { "SkillAcceleration", "SkillArmour", "SkillBenediction", "SkillBlood", "SkillCasting", "SkillWrath", "Spirit" })
        {
            migrationBuilder.Sql($"ALTER TABLE \"Guilds\" DROP COLUMN \"{column}\"");
        }
    }
}
