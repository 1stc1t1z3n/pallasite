using System.Collections.Concurrent;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microting.EntityFrameworkCore.MySql.Infrastructure;

namespace Pallasite.Game.Persistence;

internal class MySqlGameDbContext : GameDbContext
{
    /// <summary>The server's version, asked once for each connection string in the process (asking it opens a connection): a database that is upgraded needs a restart of the game</summary>
    private static readonly ConcurrentDictionary<string, ServerVersion> Versions = new();

    private readonly IOptionsSnapshot<DatabaseOptions> _options;

    public MySqlGameDbContext(IOptionsSnapshot<DatabaseOptions> options, ILoggerFactory loggerFactory,
        IHostEnvironment hostEnvironment, IEnumerable<IInterceptor> interceptors)
        : base(loggerFactory, hostEnvironment, interceptors)
    {
        _options = options;
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        var opts = _options.Get(HostingOptions.MODE_GAME);
        optionsBuilder.UseMySql(opts.ConnectionString, Versions.GetOrAdd(opts.ConnectionString, static s => EF.IsDesignTime
            ? new MySqlServerVersion(new Version(8, 4, 0)) // a migration is written without a server to ask
            : ServerVersion.AutoDetect(s)), mysql =>
        {
            // because MySQL does not support schemas: https://github.com/PomeloFoundation/Pomelo.EntityFrameworkCore.MySql/issues/1100
            mysql.SchemaBehavior(MySqlSchemaBehavior.Translate, (schema, table) => $"{schema}.{table}");
        });
    }
}