using System.Collections.Immutable;

namespace Pallasite.API;

public interface IGameServer
{
    ImmutableArray<IGameConnection> Connections { get; }
}