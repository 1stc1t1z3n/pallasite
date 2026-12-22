using Microsoft.Extensions.DependencyInjection;
using Pallasite.Caching.Extensions;

namespace Game.Caching.Extensions;

public static class ServiceExtensions
{
    public static IServiceCollection AddGameCaching(this IServiceCollection services)
    {
        services.AddPallasiteCaching();
        services.AddSingleton<ICachePlayerRepository, CachePlayerRepository>();

        return services;
    }
}