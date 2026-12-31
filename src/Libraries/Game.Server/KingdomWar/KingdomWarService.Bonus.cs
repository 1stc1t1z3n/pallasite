using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.KingdomWar;

// The winners' bonus (docs/design/combat/kingdom-war.md): a flag of the server for each kingdom with the time it ends, so it is there after a restart
internal sealed partial class KingdomWarService
{
    private ServerFlags? _flags;

    private ServerFlags Flags => _flags ??= services.GetRequiredService<ServerFlags>();

    private static string BonusFlag(EEmpire kingdom) => kingdom switch
    {
        EEmpire.SHINSOO => "kingdom_war_bonus_shinsoo",
        EEmpire.CHUNJO => "kingdom_war_bonus_chunjo",
        _ => "kingdom_war_bonus_jinno",
    };

    /// <summary>The seconds of bonus the kingdom still has: 0 for none, and for a server without the war</summary>
    private long BonusSeconds(EEmpire kingdom) =>
        !Options.Enabled || kingdom == EEmpire.NEUTRAL ? 0 : Math.Max(0, Flags.Get(BonusFlag(kingdom)) - Time.GetUtcNow().ToUnixTimeSeconds());

    /// <summary>Percent of experience the kingdom's characters have over the rest, beside the timed bonuses and outside their limit. On the tick</summary>
    internal int ExpBonusOf(EEmpire kingdom) => BonusSeconds(kingdom) > 0 ? Options.ExpBonus : 0;

    /// <summary>Percent of drop, as <see cref="ExpBonusOf"/></summary>
    internal int DropBonusOf(EEmpire kingdom) => BonusSeconds(kingdom) > 0 ? Options.DropBonus : 0;

    /// <summary>The line that says the bonus and how long it lasts, to one whose kingdom has it</summary>
    internal void TellBonus(PlayerEntity player)
    {
        var left = BonusSeconds(player.Empire);
        if (left > 0) player.SendText(Texts.KingdomWar.Bonus, Options.ExpBonus, Options.DropBonus, (left + 59) / 60);
    }

    /// <summary>The bonus to the kingdom that won, for everybody of it, from now. A second win renews the time and never adds</summary>
    private void Award(EEmpire kingdom)
    {
        Flags.Set(BonusFlag(kingdom), Time.GetUtcNow().ToUnixTimeSeconds() + Options.BonusHours * 3600L);
        foreach (var player in services.GetRequiredService<IWorld>().GetPlayers())
        {
            if (player is PlayerEntity entity && entity.Empire == kingdom) TellBonus(entity);
        }
    }
}
