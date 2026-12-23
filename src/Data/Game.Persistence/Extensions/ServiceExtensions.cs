using Pallasite.API.Extensions;
using Core.Persistence;
using Core.Persistence.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;

namespace Pallasite.Game.Persistence.Extensions;

public static class ServiceExtensions
{
    /// <summary>
    /// Only the game's database context and the erasure of an account (the login server reaches the game's tables when it erases one): no save
    /// queue, no staff log, no cleanup, which are the game server's own
    /// </summary>
    public static IServiceCollection AddGameErasure(this IServiceCollection services)
    {
        services.AddGameContext();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<GameAccountEraser>();
        return services;
    }

    private static IServiceCollection AddGameContext(this IServiceCollection services)
    {
        services.AddPallasiteDatabase(HostingOptions.MODE_GAME);
        services.AddDbContext<MySqlGameDbContext>();
        services.AddDbContext<PostgresqlGameDbContext>();
        services.AddDbContext<SqliteGameDbContext>();
        services.AddScoped<GameDbContext>(provider =>
        {
            var options = provider.GetRequiredService<IOptionsSnapshot<DatabaseOptions>>()
                .Get(HostingOptions.MODE_GAME);
            return options.Provider switch
            {
                DatabaseProvider.MYSQL => provider.GetRequiredService<MySqlGameDbContext>(),
                DatabaseProvider.POSTGRESQL => provider.GetRequiredService<PostgresqlGameDbContext>(),
                DatabaseProvider.SQLITE => provider.GetRequiredService<SqliteGameDbContext>(),
                _ => throw new InvalidOperationException(
                    $"Cannot create db context for out of range provider: {options.Provider}")
            };
        });
        return services;
    }

    public static IServiceCollection AddGameDatabase(this IServiceCollection services)
    {
        services.AddGameContext();
        services.AddScoped<IDbPlayerRepository, DbPlayerRepository>();
        services.AddScoped<GameAccountEraser>();
        services.AddOptions<GmCommandLogOptions>().BindOptions(GmCommandLogOptions.CONFIG_SECTION)
            .ValidateDataAnnotations().ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        var addGmLog = !services.Any(x => x.ServiceType == typeof(GmCommandLog));
        if (addGmLog)
        {
            services.AddSingleton<GmCommandLog>();
            services.AddSingleton<IGmCommandLog>(provider => provider.GetRequiredService<GmCommandLog>());
        }

        services.AddScoped<IDbPlayerSkillsRepository, DbPlayerSkillsRepository>();
        services.AddScoped<ICommandPermissionRepository, CommandPermissionRepository>();
        services.AddScoped<IItemRepository, ItemRepository>();
        services.AddScoped<IQuestStateRepository, QuestStateRepository>();
        services.AddScoped<IGameFlagRepository, GameFlagRepository>();
        services.AddScoped<IFriendRepository, FriendRepository>();
        services.AddScoped<IStorageRepository, StorageRepository>();
        services.AddScoped<MarketRepository>();
        services.AddScoped<IMarketRepository>(provider => provider.GetRequiredService<MarketRepository>()); // the game server puts the pool in front of it
        services.AddScoped<IMovementRepository, MovementRepository>();
        services.AddOptions<MovementOptions>().BindOptions("Movements").Validate(o => o.IsValid, MovementOptions.Error).ValidateOnStart();
        services.AddScoped<PlayerSession>(); // the character of the scope that a player entity creates
        // Hosted so the host drains it on shutdown; registered before the servers, so it stops after them
        services.AddOptions<WriteBehindOptions>().BindOptions("WriteBehind").ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton(provider => new WriteBehindQueue(provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<ILogger<WriteBehindQueue>>())
        {
            StopLimit = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<WriteBehindOptions>>().Value.StopSeconds),
            Time = provider.GetService<TimeProvider>() ?? TimeProvider.System,
            LagLimit = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<WriteBehindOptions>>().Value.LagWarningSeconds)
        });
        // the queue stops last: the host's own time must hold its limit and what stops before it
        services.AddOptions<HostOptions>().Configure<IOptions<WriteBehindOptions>>((host, queue) =>
        {
            var needed = TimeSpan.FromSeconds(queue.Value.StopSeconds + WriteBehindOptions.OthersSeconds);
            if (host.ShutdownTimeout < needed) host.ShutdownTimeout = needed;
        });
        services.AddHostedService(provider => provider.GetRequiredService<WriteBehindQueue>());
        // Registered after the queue, so they stop BEFORE it: what they write at their stop still has the queue's time (they
        // would otherwise run after it, outside the time the operators were told). Hosted services stop in reverse order.
        if (addGmLog) services.AddHostedService(provider => provider.GetRequiredService<GmCommandLog>());
        services.AddHostedService<MovementRetentionService>();

        return services;
    }
}
