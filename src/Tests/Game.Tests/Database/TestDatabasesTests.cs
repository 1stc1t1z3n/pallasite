using System.Data.Common;
using Core.Persistence;
using MySqlConnector;
using Pallasite;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>CI lost runs to a connection that timed out on a busy database server: both sides wait longer</summary>
public class TestDatabasesTests(TestDatabases databases)
{
    [Theory]
    [InlineData(DatabaseProvider.MYSQL, "Connection Timeout")]
    [InlineData(DatabaseProvider.POSTGRESQL, "Timeout")]
    public async Task ABusyServer_IsWaitedForAsync(DatabaseProvider provider, string key)
    {
        var builder = new DbConnectionStringBuilder { ConnectionString = await databases.CreateAsync(provider) };

        Assert.Equal("60", builder[key].ToString());
        if (provider != DatabaseProvider.MYSQL) return;

        builder.Remove("Database"); // not created yet
        await using var connection = new MySqlConnection(builder.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new MySqlCommand("SELECT @@connect_timeout", connection);
        Assert.Equal(60L, Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken)));
    }
}
