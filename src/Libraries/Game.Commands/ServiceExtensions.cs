using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Extensions;
using Pallasite.Caching.Extensions;

namespace Pallasite.Game.Commands;

public static class ServiceExtensions
{
    public static IServiceCollection AddGameCommands(this IServiceCollection services)
    {
        services.AddPallasiteCaching();
        services.AddOptions<GameCommandOptions>().BindConfiguration(GameCommandOptions.CONFIG_SECTION);
        services.AddLoadable<ICommandManager, CommandManager>();
        return services;
    }
}