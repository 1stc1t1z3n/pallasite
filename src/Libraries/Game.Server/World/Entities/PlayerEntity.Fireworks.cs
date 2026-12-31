using Pallasite.API.Core.Models;
using Pallasite.API.Packets;

namespace Pallasite.Game.World.Entities;

/// <summary>The fireworks (docs/design/items/fireworks.md): a sight for those around, with no effect in the game</summary>
public partial class PlayerEntity
{
    private TimeSpan? _fireworkAt;

    /// <summary>
    /// One of the stack, and <paramref name="kind"/> flies up from him for him and for who sees him. Nothing, and the
    /// item kept, while dead or sooner than <c>Game:Special:FireworkWaitMs</c> after the last one
    /// </summary>
    internal async Task SetOffFireworkAsync(ItemInstance firework, byte kind)
    {
        if (Dead || _fireworkAt is { } last && HitClock - last < TimeSpan.FromMilliseconds(_special.FireworkWaitMs)) return;
        _fireworkAt = HitClock; // before the write: a second one finds it
        await UseOneAsync(firework); // only after the unit has held: a refused write shows nothing

        var fly = new CreateFly { Kind = kind, StartVid = Vid, EndVid = Vid };
        Connection.Send(fly);
        foreach (var entity in NearbyEntities)
        {
            if (entity is PlayerEntity near && !IsHiddenFrom(near)) near.Connection.Send(fly);
        }
    }
}
