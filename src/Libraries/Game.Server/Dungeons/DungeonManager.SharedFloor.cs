using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.World;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// The first floor that everybody shares (docs/design/dungeons/dungeon-pieces.md, P12): the guard's map itself, open as any other, with a stone of the
/// dungeon's own on a clock from its own start. The group of the last blow, or the whole floor when the file says so, goes up by the way of the guard,
/// into a copy of its own.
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
            if (rules.At is not null)
            {
                // the object of an open floor: it only stands
                if (at.Stone is not { Map: not null, Dead: false } && world is World.World open && open.GetMapByName(at.File.Map) is Map floor)
                    at.Stone = floor.SpawnMonster(rules.Npc, rules.X, rules.Y);
                continue;
            }

            if (at.Stone is { Dead: true } fallen)
            {
                at.Stone = null;
                at.Breaker = fallen.Slayer is { Map: not null } slayer ? slayer : null; // the last blow: one, whoever else hit it; nobody's when no player gave it
                at.Rises = clock.Advance(ctx.Timestamp, TimeSpan.FromSeconds(rules.AfterSeconds));
                if (at.Breaker is { } by && rules.AfterSeconds > 0)
                {
                    // told at once, so nobody near is taken by surprise; who joins the party before it goes up goes too
                    foreach (var member in rules.WholeFloor ? Standing(at.File) : GroupOf(by))
                    {
                        member.SendText(rules.WholeFloor ? Texts.Dungeons.StoneRisingAll : Texts.Dungeons.StoneRising, rules.AfterSeconds);
                    }
                }
            }

            if (at.Breaker is { } breaker && ctx.ElapsedSince(at.Rises) >= TimeSpan.Zero)
            {
                at.Breaker = null;
                if (NoFreeCopyFor(at.File, breaker, ctx.Timestamp)) at.Sooner = clock.Advance(ctx.Timestamp, TimeSpan.FromSeconds(rules.RetrySeconds));
            }

            if (at.Breaker is not null) continue; // the turns wait while a group is on its way up (a second fall would take its place)

            var due = false;
            var every = TimeSpan.FromSeconds(rules.EverySeconds);
            if (at.Next is not { } next) (due, at.Next) = (true, clock.Advance(ctx.Timestamp, every));
            else if (ctx.ElapsedSince(next) >= TimeSpan.Zero) (due, at.Next) = (true, clock.Advance(next, every));
            if (at.Sooner is { } sooner && ctx.ElapsedSince(sooner) >= TimeSpan.Zero) (due, at.Sooner) = (true, null);

            if (!due || at.Stone is { Map: not null }) continue; // one stands at most
            if (world is World.World real && real.GetMapByName(at.File.GuardMap) is Map map) at.Stone = map.SpawnMonster(rules.Stone, rules.X, rules.Y);
        }
    }

    /// <summary>The breaker and who is online of his party, now</summary>
    private List<PlayerEntity> GroupOf(PlayerEntity breaker)
    {
        var real = (World.World)world;
        var group = new List<PlayerEntity> { breaker };
        foreach (var other in breaker.Party?.Members ?? [])
        {
            if (other.Id != breaker.Player.Id && real.GetPlayerByPid(other.Id) is PlayerEntity { LeftTheGame: false } online) group.Add(online);
        }

        return group;
    }

    /// <summary>Staff who only watches: hidden. Staff who stands there openly is a player as any other</summary>
    private static bool OnlyWatches(PlayerEntity player) =>
        player.Invisible || player.Groups.Count > 0 && (player.AffectFlags & (ulong)(EAffectFlags.INVISIBILITY | EAffectFlags.EUNHYUNG)) != 0;

    /// <summary>Everybody on the guard's map (the open one, never a copy), but staff who only watches</summary>
    private List<PlayerEntity> Standing(DungeonFile dungeon) =>
        ((World.World)world).GetMapByName(dungeon.GuardMap) is Map map ? map.Entities.OfType<PlayerEntity>().Where(p => !p.LeftTheGame && !OnlyWatches(p)).ToList() : [];

    /// <summary>The whole floor in the order it takes the places: the breaker, then his party, then the others, the nearest to the stone first</summary>
    private List<PlayerEntity> Floor(DungeonFile dungeon, PlayerEntity breaker, Map map)
    {
        var (x, y) = Corner(map, dungeon.SharedFloor!.X, dungeon.SharedFloor.Y);
        var party = GroupOf(breaker);
        return Standing(dungeon)
            .OrderBy(p => p == breaker ? 0 : party.Contains(p) ? 1 : 2)
            .ThenBy(p => Math.Pow(p.PositionX - x, 2) + Math.Pow(p.PositionY - y, 2))
            .ToList();
    }

    /// <summary>
    /// Who goes up does so by the rules of the guard (level, alive, free, no fresh fight with a player, the limit of copies of his account and
    /// address), with no question, and whoever fails stays below while the others go. By the party: those of the breaker's party near him, or he
    /// alone, and the breaker need not be of the level to open the way for the others. By the whole floor: everybody on the map, in a party or not,
    /// up to <c>most</c>. True only when there was no free copy, which brings the stone back early; whatever else keeps them down, the stone keeps
    /// its time
    /// </summary>
    private bool NoFreeCopyFor(DungeonFile dungeon, PlayerEntity breaker, ServerTimestamp now)
    {
        var real = (World.World)world;
        var whole = dungeon.SharedFloor!.WholeFloor;
        if (real.GetMapByName(dungeon.GuardMap) is not Map map || (!whole && breaker.LeftTheGame)) return false;

        var group = whole ? Floor(dungeon, breaker, map) : GroupOf(breaker);
        var most = whole ? dungeon.SharedFloor.Most : dungeon.Entry.MaxPlayers;
        var going = new List<PlayerEntity>();
        foreach (var member in group)
        {
            // on the whole floor each one answers for himself: the reasons are told to him, and nobody has to be near anybody
            if (!member.MayEnter(dungeon.Map) || !Ready(real, member, whole ? member : breaker, map, dungeon, fromStone: true) ||
                (whole && TooManyRuns(member))) continue;
            if (going.Count < most) going.Add(member);
            else if (whole) member.SendText(Texts.Dungeons.StoneFull, most);
        }

        if (going.Count < dungeon.Entry.MinPlayers)
        {
            foreach (var member in whole ? going : [breaker]) member.SendText(Texts.Dungeons.Members, dungeon.Entry.MinPlayers, most);
            return false;
        }

        // the run is counted on the account of the one it is made for
        if ((!whole && TooManyRuns(breaker)) || Go(whole ? going[0] : breaker, dungeon, going, now)) return false;

        foreach (var member in group) member.SendText(Texts.Dungeons.StoneSooner, dungeon.SharedFloor!.RetrySeconds);
        return true;
    }

    /// <summary>M8: the guard takes one player to the open floor, asking of him what he would ask at the door</summary>
    private bool TakeToFloor(PlayerEntity player, DungeonFile dungeon, DungeonPoint at)
    {
        var real = (World.World)world;
        if (player.WhyNotEnter(dungeon.Map) is { } closed)
        {
            player.SendText(closed.Text, closed.Argument);
            return false;
        }

        if (real.GetMapByName(dungeon.GuardMap) is not Map map || player.SpawnedOn != map || map.IsCopy || real.GetMapByName(dungeon.Map) is not Map floor)
        {
            player.SendText(Texts.Dungeons.WrongPlace);
            return false;
        }

        if (!Ready(real, player, player, map, dungeon)) return false;
        var (x, y) = Corner(floor, at.X, at.Y);
        player.EnterFloor(x, y);
        return true;
    }

    /// <summary>M8: who logged out on an open floor comes back to it while he still has its level and its quest; the wait is not asked</summary>
    public bool MayStay(PlayerEntity player, string mapName) => _byId.Values.Any(d => d.SharedFloor?.At is not null &&
        string.Equals(d.Map, mapName, StringComparison.OrdinalIgnoreCase) && HasLevel(player, d.Entry) && HasQuest(player, d.Entry));

    /// <summary>
    /// M8: an item given to an NPC. True when the NPC is the object of an open floor and the item is its own: the party of who dragged it goes up,
    /// by the rules of the stone, its living members wherever on the floor, and one item goes from him when the copy is made
    /// </summary>
    public bool Takes(IEntity npc, IPlayerEntity player, ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(item);
        if (player is not PlayerEntity by || _stones.Find(s => ReferenceEquals(s.Stone, npc)) is not { File: { SharedFloor: { At: not null } rules } dungeon }
            || item.ItemId != rules.Item) return false;

        var real = (World.World)world;
        if (real.GetMapByName(dungeon.Map) is not Map floor || by.SpawnedOn != floor) return true;
        var owner = by.Party?.Id ?? -(long)by.Player.Id;
        if (_running.Exists(r => r.File == dungeon && !r.Copy.Closing && r.Copy.Owner == owner))
        {
            by.SendText(Texts.Dungeons.GroupInside);
            return true;
        }

        if (TooManyRuns(by)) return true;
        if (!by.MayEnter(dungeon.Map))
        {
            by.SendText(Texts.Travel.MapClosed);
            return true;
        }

        // the dragger pays and goes, or nobody does: his own checks come first, and he reads his own reason
        if (!Ready(real, by, by, floor, dungeon, fromStone: true, anywhere: true)) return true;
        // that very stack: not worn, and free in the bag
        if (!by.MaySpend(item))
        {
            by.SendText(Texts.Dungeons.ItemNotFree);
            return true;
        }

        var going = new List<PlayerEntity> { by };
        foreach (var member in GroupOf(by).Skip(1))
        {
            if (!member.MayEnter(dungeon.Map) || !Ready(real, member, by, floor, dungeon, fromStone: true, anywhere: true)) continue;
            if (going.Count < dungeon.Entry.MaxPlayers) going.Add(member);
        }

        if (going.Count < dungeon.Entry.MinPlayers) by.SendText(Texts.Dungeons.Members, dungeon.Entry.MinPlayers, dungeon.Entry.MaxPlayers);
        else Go(by, dungeon, going, clock.Now, item);
        return true;
    }

    /// <summary>The guard of a shared floor lets nobody in: the stone is the way up</summary>
    private void TellStone(PlayerEntity player, DungeonFile dungeon, ServerTimestamp now)
    {
        var at = _stones.Find(s => s.File == dungeon);
        if (at?.Stone is { Dead: false, Map: not null } || at?.Next is not { } next)
        {
            player.SendText(dungeon.SharedFloor!.WholeFloor ? Texts.Dungeons.StoneStandsAll : Texts.Dungeons.StoneStands);
            return;
        }

        var back = at.Sooner is { } sooner && sooner < next ? sooner : next;
        player.SendText(Texts.Dungeons.StoneBackIn, Math.Max(1, (int)Math.Ceiling(clock.ElapsedBetween(now, back).TotalMinutes)));
    }
}
