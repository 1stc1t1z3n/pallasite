using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// The first floor that everybody shares (docs/design/dungeon-pieces.md, P12): the guard's map itself, open as any other, with a stone of the
/// dungeon's own on a clock from its own start. The group of the last blow goes up by the way of the guard, into a copy of its own.
/// Nothing of it is saved: after a restart a stone stands again
/// </summary>
internal sealed partial class DungeonManager
{
    private readonly List<SharedStone> _stones = [];

    private sealed class SharedStone(DungeonFile file)
    {
        public DungeonFile File { get; } = file;
        public MonsterEntity? Stone { get; set; }
        /// <summary>The next turn of the clock (null: it has not started)</summary>
        public ServerTimestamp? Next { get; set; }
        /// <summary>A stone that nobody could go up from is back before its turn</summary>
        public ServerTimestamp? Sooner { get; set; }
        /// <summary>Who gave the last blow, while his group waits to go up</summary>
        public PlayerEntity? Breaker { get; set; }
        public ServerTimestamp Rises { get; set; }
    }

    private void UpdateStones(TickContext ctx)
    {
        for (var i = 0; i < _stones.Count; i++)
        {
            var at = _stones[i];
            var rules = at.File.SharedFloor!;
            if (at.Stone is { Dead: true } fallen)
            {
                at.Stone = null;
                at.Breaker = fallen.LastAttacker; // the last blow: one, whoever else hit it
                at.Rises = clock.Advance(ctx.Timestamp, TimeSpan.FromSeconds(rules.AfterSeconds));
            }

            if (at.Breaker is { } breaker && ctx.ElapsedSince(at.Rises) >= TimeSpan.Zero)
            {
                at.Breaker = null;
                if (!Rise(at.File, breaker, ctx.Timestamp)) at.Sooner = clock.Advance(ctx.Timestamp, TimeSpan.FromSeconds(rules.RetrySeconds));
            }

            var due = false;
            var every = TimeSpan.FromSeconds(rules.EverySeconds);
            if (at.Next is not { } next) (due, at.Next) = (true, clock.Advance(ctx.Timestamp, every));
            else if (ctx.ElapsedSince(next) >= TimeSpan.Zero) (due, at.Next) = (true, clock.Advance(next, every));
            if (at.Sooner is { } sooner && ctx.ElapsedSince(sooner) >= TimeSpan.Zero) (due, at.Sooner) = (true, null);

            // one stands at most, and none while a group is on its way up (a second fall would take its place)
            if (!due || at.Breaker is not null || at.Stone is { Map: not null }) continue;
            if (world is World.World real && real.GetMapByName(at.File.GuardMap) is Map map) at.Stone = map.SpawnMonster(rules.Stone, rules.X, rules.Y);
        }
    }

    /// <summary>
    /// The group of the breaker goes up: those of his party who could enter at the guard (level, near him, alive, free), or he alone. False: nobody
    /// went, and they were told. No question, and the limits of copies of an account or an address do not count here
    /// </summary>
    private bool Rise(DungeonFile dungeon, PlayerEntity breaker, ServerTimestamp now)
    {
        var real = (World.World)world;
        if (breaker.LeftTheGame || real.GetMapByName(dungeon.GuardMap) is not Map map) return false;

        var group = new List<PlayerEntity> { breaker };
        foreach (var other in breaker.Party?.Members ?? [])
        {
            if (other.Id != breaker.Player.Id && real.GetPlayerByPid(other.Id) is PlayerEntity { LeftTheGame: false } online) group.Add(online);
        }

        var going = group.Where(m => m.MayEnter(dungeon.Map) && Ready(real, m, breaker, map, dungeon, fromStone: true)).Take(dungeon.Entry.MaxPlayers).ToList();
        if (going.Count < dungeon.Entry.MinPlayers) breaker.SendText(Texts.Dungeons.Members, dungeon.Entry.MinPlayers, dungeon.Entry.MaxPlayers);
        else if (Go(breaker, dungeon, going, now)) return true;

        foreach (var member in group) member.SendText(Texts.Dungeons.StoneSooner, dungeon.SharedFloor!.RetrySeconds);
        return false;
    }

    /// <summary>The guard of a shared floor lets nobody in: the stone is the way up</summary>
    private void TellStone(PlayerEntity player, DungeonFile dungeon, ServerTimestamp now)
    {
        var at = _stones.Find(s => s.File == dungeon);
        if (at?.Stone is { Dead: false, Map: not null } || at?.Next is not { } next)
        {
            player.SendText(Texts.Dungeons.StoneStands);
            return;
        }

        var back = at.Sooner is { } sooner && sooner < next ? sooner : next;
        player.SendText(Texts.Dungeons.StoneBackIn, Math.Max(1, (int)Math.Ceiling(clock.ElapsedBetween(now, back).TotalMinutes)));
    }
}
