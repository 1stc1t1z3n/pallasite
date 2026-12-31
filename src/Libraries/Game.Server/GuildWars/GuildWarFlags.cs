using Pallasite.API;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.GuildWars;

/// <summary>One side's flag on the copy of a flag war: standing at its base, carried, on the ground, or nowhere after a point (tick only)</summary>
internal sealed class WarFlag(uint guild, uint vnum, ulong effect, (int X, int Y) home)
{
    public uint Guild { get; } = guild;
    public uint Vnum { get; } = vnum;
    public ulong Effect { get; } = effect;
    public (int X, int Y) Home { get; } = home;

    /// <summary>Where it stands when nobody carries it</summary>
    public (int X, int Y) At { get; set; } = home;

    public PlayerEntity? Carrier { get; set; }
    public MonsterEntity? Npc { get; set; }

    /// <summary>Not at home: when it goes back</summary>
    public DateTime? BackAt { get; set; }

    /// <summary>After a point it is nowhere until <see cref="BackAt"/></summary>
    public bool Resting { get; set; }
}

/// <summary>The flag war (type 2, docs/design/guilds/guild-war-maps.md, section 8). Looked at every half second on the tick; memory only</summary>
internal sealed class GuildWarFlags(GuildWarBook book, GuildWarScore score)
{
    /// <summary>The effects 36 and 37 of the two effect fields: whose flag is carried</summary>
    internal const ulong EffectOfA = 1UL << 35, EffectOfB = 1UL << 36;

    private const uint FlagOfA = 20035, FlagOfB = 20036, BaseNpc = 20038;
    private const long Reach = 500; // 5 m
    private static readonly TimeSpan GoesHomeAfter = TimeSpan.FromSeconds(10);

    public void Step()
    {
        foreach (var war in book.Wars)
        {
            if (war is not { Type: War.FlagType, Status: GuildWarStatus.OnWar, Copy: { Closing: false } copy }) continue;
            if (war.Over) Clear(war);
            else Step(war, copy, book.Now);
        }
    }

    private void Step(War war, Map copy, DateTime now)
    {
        var flags = war.Flags ?? Plant(war, copy);
        foreach (var flag in flags)
        {
            if (flag.Carrier is { } carrier)
            {
                Carried(war, copy, flags, flag, carrier, now);
                continue;
            }

            if (now >= flag.BackAt) GoHome(copy, flag);
            if (!flag.Resting) flag.Npc ??= copy.SpawnAt(flag.Vnum, flag.At.X, flag.At.Y);
        }

        foreach (var entity in copy.Entities)
        {
            // a living fighter of one of the two sides: who watches and the unseen staff touch nothing; one flag each
            if (entity is not PlayerEntity { Invisible: false, Dead: false, LeftTheGame: false, WarpTo: null, CarriesWarFlag: false, Player.GuildId: { } guild } fighter ||
                !war.Has(guild)) continue;
            foreach (var flag in flags)
            {
                // his own only when it is away from its base
                if (flag.Carrier is not null || flag.Resting || !Near(fighter, flag.At) || (guild == flag.Guild && flag.At == flag.Home)) continue;
                Despawn(copy, flag.Npc);
                (flag.Npc, flag.BackAt, flag.Carrier) = (null, null, fighter);
                fighter.HoldWarFlag(flag.Effect);
                Tell(copy, Texts.War.FlagTaken, fighter.Name, war.NameOf(flag.Guild));
                break;
            }
        }
    }

    private void Carried(War war, Map copy, WarFlag[] flags, WarFlag flag, PlayerEntity carrier, DateTime now)
    {
        if (carrier.LeftTheGame || carrier.Dead || carrier.Invisible || carrier.WarpTo is not null || !ReferenceEquals(carrier.Map, copy) ||
            carrier.Player.GuildId is not { } mine)
        {
            Drop(copy, flag, now);
            return;
        }

        if (!Near(carrier, flags[mine == war.A ? 0 : 1].Home)) return;
        if (flag.Guild == mine)
        {
            GoHome(copy, flag); // his own brought back: no point
            return;
        }

        score.Score(war, mine, 1, 0);
        foreach (var each in flags)
        {
            GoHome(copy, each);
            (each.Resting, each.BackAt) = (true, now + GoesHomeAfter);
        }

        Tell(copy, Texts.War.FlagScored, carrier.Name, war.NameOf(mine), war.ScoreOf(mine), war.ScoreOf(war.Other(mine)));
    }

    /// <summary>A carrier died or leaves the world: the flag stays where he was</summary>
    public void Drop(PlayerEntity carrier)
    {
        foreach (var war in book.Wars)
        {
            if (war.Copy is not { } copy || war.Flags is not { } flags) continue;
            foreach (var flag in flags)
            {
                if (flag.Carrier == carrier) Drop(copy, flag, book.Now);
            }
        }
    }

    /// <summary>The war is over, whatever ended it: nobody carries, no flag and no base stands</summary>
    public static void Clear(War war)
    {
        if (war is not { Flags: { } flags, Copy: { } copy }) return;
        foreach (var flag in flags) GoHome(copy, flag);
        foreach (var npc in war.Bases) Despawn(copy, npc);
        war.Flags = null;
    }

    private static WarFlag[] Plant(War war, Map copy)
    {
        var (a, b) = (war.Landing(war.A, copy), war.Landing(war.B, copy));
        war.Bases = [copy.SpawnAt(BaseNpc, a.X, a.Y), copy.SpawnAt(BaseNpc, b.X, b.Y)];
        return war.Flags = [new WarFlag(war.A, FlagOfA, EffectOfA, a), new WarFlag(war.B, FlagOfB, EffectOfB, b)];
    }

    private static void Drop(Map copy, WarFlag flag, DateTime now)
    {
        var carrier = flag.Carrier!;
        flag.Carrier = null;
        carrier.LetGoOfWarFlag();
        var (x, y) = (carrier.PositionX, carrier.PositionY);
        flag.At = copy.IsPositionInside(x, y) ? (x, y) : flag.Home;
        flag.BackAt = now + GoesHomeAfter;
        if (!copy.Closing) flag.Npc = copy.SpawnAt(flag.Vnum, flag.At.X, flag.At.Y);
    }

    // taken from whoever has it and from where it stands; the next look puts it up at its base
    private static void GoHome(Map copy, WarFlag flag)
    {
        flag.Carrier?.LetGoOfWarFlag();
        Despawn(copy, flag.Npc);
        (flag.Carrier, flag.Npc, flag.At, flag.BackAt, flag.Resting) = (null, null, flag.Home, null, false);
    }

    private static void Despawn(Map copy, MonsterEntity? npc)
    {
        if (npc is not null && !copy.Closing) copy.DespawnEntity(npc); // a closing copy empties itself
    }

    private static bool Near(PlayerEntity player, (int X, int Y) at)
    {
        long dx = player.PositionX - at.X, dy = player.PositionY - at.Y;
        return dx * dx + dy * dy <= Reach * Reach;
    }

    private static void Tell(Map copy, Text text, params object?[] arguments)
    {
        foreach (var player in copy.Entities.OfType<PlayerEntity>()) player.SendText(text, arguments);
    }
}
