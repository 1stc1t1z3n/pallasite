using Pallasite.API;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types;
using Pallasite.Core.Networking;
using Pallasite.Extensions;
using Pallasite.Networking;

namespace Pallasite.Auth;

public class AuthServer : ServerBase<AuthConnection>
{
    private readonly ILogger<AuthServer> _logger;
    private readonly ICacheManager _cacheManager;

    public AuthServer([FromKeyedServices(HostingOptions.MODE_AUTH)] IPacketManager packetManager,
        ILogger<AuthServer> logger,
        IServiceProvider serviceProvider, ServerClock clock, ICacheManager cacheManager)
        : base(packetManager, logger, serviceProvider, clock, HostingOptions.MODE_AUTH)
    {
        _logger = logger;
        _cacheManager = cacheManager;
    }

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        // Register auth server features
        RegisterNewConnectionListener(NewConnection);
        StartListening();

        var pong = await _cacheManager.PingAsync();
        if (!pong)
        {
            _logger.LogError("Failed to ping redis server");
        }
    }

    private bool NewConnection(IConnection connection)
    {
        connection.SetPhase(EPhase.AUTH);
        return true;
    }
}