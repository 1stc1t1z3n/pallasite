using Pallasite.API.Game.World;
using Pallasite.Core.Event;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

/// <summary>
/// For what is read at a player's entry: after a read that failed it is tried again while he is in the game, as what depends on it stays
/// refused until one succeeds. One waiting read for each player. Tick
/// </summary>
internal sealed class ReadRetry(EventSystem events)
{
    public static readonly TimeSpan After = TimeSpan.FromSeconds(10);

    private readonly HashSet<IPlayerEntity> _waiting = [];

    public void Again(IPlayerEntity player, Func<Task> read)
    {
        if (player is PlayerEntity { LeftTheGame: true } || !_waiting.Add(player)) return;
        events.EnqueueEvent(() =>
        {
            _waiting.Remove(player);
            if (player is not PlayerEntity { LeftTheGame: true }) _ = read();
            return TimeSpan.Zero;
        }, After);
    }
}
