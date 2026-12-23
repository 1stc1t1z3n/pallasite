using System.Collections.Concurrent;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microting.EntityFrameworkCore.MySql.Infrastructure;

namespace Pallasite.Auth.Persistence;

internal class MySqlAuthDbContext : AuthDbContext
{
    /// <summary>The server's version, asked once for each connection string in the process (asking it opens a connection): a database that is upgraded needs a restart</summary>
    private static readonly ConcurrentDictionary<string, ServerVersion> Versions = new();

    private readonly IOptionsSnapshot<DatabaseOptions> _options;

    public MySqlAuthDbContext(IOptionsSnapshot<DatabaseOptions> options, ILoggerFactory loggerFactory) : base(
        loggerFactory)
    {
        _options = options;
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        var opts = _options.Get(HostingOptions.MODE_AUTH);
        optionsBuilder.UseMySql(opts.ConnectionString, Versions.GetOrAdd(opts.ConnectionString, ServerVersion.AutoDetect), mysql =>
        {
            // because MySQL does not support schemas: https://github.com/PomeloFoundation/Pomelo.EntityFrameworkCore.MySql/issues/1100
            mysql.SchemaBehavior(MySqlSchemaBehavior.Translate, (schema, table) => $"{schema}.{table}");
        });
    }
}
