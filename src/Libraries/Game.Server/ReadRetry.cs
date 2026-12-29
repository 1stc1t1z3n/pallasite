using Pallasite.API.Game.World;
using Pallasite.Core.Event;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

/// <summary>
/// For what is read at a player's entry: after a read that failed it is tried again while he is in the game, as what depends on it stays
/// refused until one succeeds. One waiting read for each player, later after each failure in a row. Tick
/// </summary>
internal sealed class ReadRetry(EventSystem events)
{
    private readonly HashSet<IPlayerEntity> _waiting = [];
    private readonly Dictionary<IPlayerEntity, int> _failures = [];

    /// <summary>
    /// 10, 20, 40 and then 55 s, plus each character's own part of up to 4.9 s: who failed together does not ask again together. Under 60 s
    /// </summary>
    public static TimeSpan Delay(uint characterId, int failures) =>
        TimeSpan.FromSeconds(Math.Min(10 << Math.Clamp(failures - 1, 0, 3), 55)) + TimeSpan.FromMilliseconds(characterId % 50 * 100);

    public void Again(IPlayerEntity player, Func<Task> read)
    {
        if (Gone(player) || !_waiting.Add(player)) return;
        var failures = _failures[player] = _failures.GetValueOrDefault(player) + 1;
        events.EnqueueEvent(() =>
        {
            _waiting.Remove(player);
            if (!Gone(player)) _ = ReadAsync(player, read);
            return TimeSpan.Zero;
        }, Delay(player.Player.Id, failures));
    }

    // he may leave while it runs, and a read that then returns calls neither Done nor Again
    private async Task ReadAsync(IPlayerEntity player, Func<Task> read)
    {
        try
        {
            await read();
        }
        finally
        {
            Gone(player);
        }
    }

    /// <summary>The players with a failure still counted</summary>
    public int Counted => _failures.Count;

    /// <summary>A read succeeded: a later failure waits the shortest time again</summary>
    public void Done(IPlayerEntity player) => _failures.Remove(player);

    private bool Gone(IPlayerEntity player)
    {
        if (player is not PlayerEntity { LeftTheGame: true }) return false;
        _failures.Remove(player);
        return true;
    }
}
