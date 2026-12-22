namespace Pallasite.API.PluginTypes;

public interface ISingletonPlugin
{
    Task InitializeAsync(CancellationToken token = default);
}