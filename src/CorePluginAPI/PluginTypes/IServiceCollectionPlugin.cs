using Microsoft.Extensions.DependencyInjection;

namespace Pallasite.API.PluginTypes;

public interface IServiceCollectionPlugin
{
    void ModifyServiceCollection(IServiceCollection services);
}