using Microsoft.Extensions.DependencyInjection;

namespace Core.Persistence.Extensions;

public static class ServiceExtensions
{
    public static IServiceCollection AddPallasiteDatabase(this IServiceCollection services, string mode)
    {
        services.AddOptions<DatabaseOptions>(mode)
            .BindConfiguration("Database")
            .ValidateDataAnnotations();

        return services;
    }
}
