using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Extensions;

namespace Core.Persistence.Extensions;

public static class ServiceExtensions
{
    public static IServiceCollection AddPallasiteDatabase(this IServiceCollection services, string mode)
    {
        services.AddOptions<DatabaseOptions>(mode)
            .BindOptions("Database")
            .ValidateDataAnnotations();

        return services;
    }
}
