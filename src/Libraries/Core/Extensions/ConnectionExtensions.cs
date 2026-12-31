using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.Core.Packets;

namespace Pallasite.Extensions;

public static class ConnectionExtensions
{
    public static void SetPhase(this IConnection connection, EPhase phase)
    {
        ArgumentNullException.ThrowIfNull(connection);
        connection.Phase = phase;
        connection.Send(new GcPhase { Phase = connection.Phase });
    }
}