using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pallasite.Auth.Persistence.Migrations.Mysql;

/// <summary>
/// Account names unique ignoring case, in the database (see <see cref="AccountNames"/>): a plain unique index: the column's collation (utf8mb4_0900_ai_ci on MySQL, utf8mb4_general_ci on MariaDB) already ignores case, and MariaDB has no functional index.
/// Only the index is created and nothing else: names that differ only in case make the statement fail as a whole,
/// with no row renamed or deleted and the migration not recorded. The hosts look for them first
/// (<see cref="AccountNames.EnsureNoDuplicatesAsync"/>) and stop with their ids. The model does not change: EF has
/// no portable lower() index, so it is SQL.
/// </summary>
public partial class _20261227100000_UniqueAccountNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CREATE UNIQUE INDEX `IX_accounts_Username_IgnoreCase` ON `accounts` (`Username`)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX `IX_accounts_Username_IgnoreCase` ON `accounts`");
    }
}
