using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Core.Utils;
using Pallasite.Game.Extensions;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;

#pragma warning disable CA5394 // game draws of the DI's Random, not secrets

namespace Pallasite.Game.Dungeons;

/// <summary>The one clock of a boss with moves (docs/design/dungeons/dungeon-pieces.md, P17). Made with the boss: a tick allocates nothing</summary>
internal sealed class BossClock
{
    public BossClock(PhaseBoss boss)
    {
        Boss = boss;
        var moves = boss.Moves ?? [];
        (UsedAt, Pause) = (new ServerTimestamp?[moves.Count], new double[moves.Count]);
        var bands = boss.Bands ?? [];
        Orders = new int[bands.Count + 1][]; // the last one: no band fits
        for (var b = 0; b <= bands.Count; b++)
        {
            var named = b < bands.Count ? bands[b].Order ?? [] : [];
            Orders[b] = [.. named.Select(id => moves.Select((m, i) => (m, i)).First(x => x.m.Id == id).i), .. Enumerable.Range(0, moves.Count).Where(i => !named.Contains(moves[i].Id))];
        }
    }

    public PhaseBoss Boss { get; }
    public ServerTimestamp?[] UsedAt { get; }
    public double[] Pause { get; }
    public int[][] Orders { get; }

    public BossMove? Move { get; set; }
    public ServerTimestamp Since { get; set; }
    public bool Landed { get; set; }
    public EPlayerClass? First { get; set; }
    public EPlayerClass? Second { get; set; }
    public EPlayerGender? Sex { get; set; }

    /// <summary>A move is under way: the boss stands, and gives no plain blow</summary>
    public bool Holding => Move is not null;

    public bool PlainBlows => Boss.PlainBlows;

    /// <summary>The index of the band the life of the boss is in; the number of bands when none fits</summary>
    public int BandOf(MonsterEntity boss)
    {
        var bands = Boss.Bands;
        var found = bands?.Count ?? 0;
        for (var i = 0; i < (bands?.Count ?? 0); i++)
        {
            if (boss.Health * 100 <= bands![i].BelowPercent * boss.MaxHealth && (found == bands.Count || bands[i].BelowPercent < bands[found].BelowPercent)) found = i;
        }

        return found;
    }

    public BossBand? Band(MonsterEntity boss) => BandOf(boss) is var i && i < (Boss.Bands?.Count ?? 0) ? Boss.Bands![i] : null;
}

internal sealed partial class DungeonRun
{
    private readonly List<MonsterEntity> _bosses = []; // the living ones with a clock
    private readonly List<PlayerEntity> _struck = [];

    private void MoveBosses(TickContext ctx)
    {
        if (Now != Stage.Fighting) return;
        for (var i = _bosses.Count - 1; i >= 0; i--)
        {
            if (i < _bosses.Count && _bosses[i] is { Dead: false, Moves: { } clock } boss) MoveBoss(boss, clock, ctx);
        }
    }

    internal void MoveBoss(MonsterEntity boss, BossClock clock, TickContext ctx)
    {
        if (clock.Move is { } under)
        {
            var passed = ctx.ElapsedSince(clock.Since).TotalSeconds;
            if (!clock.Landed && passed >= under.HitAfter)
            {
                clock.Landed = true;
                if (!boss.IsStunned) Land(boss, clock, under, ctx); // stunned by then: the move is lost
            }

            if (passed >= under.Hold) clock.Move = null;
            return;
        }

        var moves = clock.Boss.Moves;
        if (moves is null || boss.IsStunned || (boss.Target is null && boss.Health >= boss.MaxHealth)) return; // not before the fight
        if (boss.Health * 100 > clock.Boss.MovesBelowPercent * boss.MaxHealth) return;
        var band = clock.BandOf(boss);
        var pausePercent = clock.Band(boss)?.PausePercent ?? 100;
        var order = clock.Orders[band];
        for (var i = 0; i < order.Length; i++)
        {
            var at = order[i];
            if (clock.UsedAt[at] is { } used && ctx.ElapsedSince(used).TotalSeconds < clock.Pause[at] * pausePercent / 100) continue;
            var move = moves[at];
            if (NearestWithin(boss, ReachOf(boss, move)) is not { } near) continue;
            Begin(boss, clock, at, move, near, ctx);
            return;
        }
    }

    /// <summary>The reach of the file, counted from the boss's edge as a melee hit on it is</summary>
    private static int ReachOf(MonsterEntity boss, BossMove move) => (int)(move.Reach * 100) + PlayerEntity.MeleeReach(boss) - PlayerEntity.MELEE_REACH;

    /// <summary>Not one who is dead, on safe ground or under the protection of a restart: nothing of a move touches him</summary>
    private static bool Reached(MonsterEntity boss, PlayerEntity player, int reach) =>
        !player.Invisible &&
        !player.Dead && !player.ReviveProtected && !Entity.InSafeZone(boss, player) &&
        MathUtils.DistanceApprox(player.PositionX - boss.PositionX, player.PositionY - boss.PositionY) <= reach;

    private PlayerEntity? NearestWithin(MonsterEntity boss, int reach)
    {
        PlayerEntity? nearest = null;
        var best = long.MaxValue;
        var all = Copy.EntityList;
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i] is not PlayerEntity player || !Reached(boss, player, reach)) continue;
            long dx = player.PositionX - boss.PositionX, dy = player.PositionY - boss.PositionY, d = dx * dx + dy * dy;
            if (d < best) (nearest, best) = (player, d);
        }

        return nearest;
    }

    private double Draw(IReadOnlyList<double>? range) => range is null ? 0 : range[0] + dice.NextDouble() * (range[1] - range[0]);

    private void Begin(MonsterEntity boss, BossClock clock, int index, BossMove move, PlayerEntity near, TickContext ctx)
    {
        (clock.Move, clock.Since, clock.Landed, clock.UsedAt[index], clock.Pause[index]) = (move, ctx.Timestamp, false, ctx.Timestamp, Draw(move.Pause));
        var match = move.Match;
        clock.First = match?.ClassDraws >= 1 ? (EPlayerClass)dice.Next(classes) : null;
        clock.Second = match?.ClassDraws >= 2 ? (EPlayerClass)dice.Next(classes) : null;
        clock.Sex = match is not null && dice.Next(100) < match.SexPercent ? (dice.Next(2) == 0 ? EPlayerGender.MALE : EPlayerGender.FEMALE) : null;

        boss.Stop();
        var target = boss.Target ?? near;
        boss.Rotation = (float)MathUtils.Rotation(target.PositionX - boss.PositionX, target.PositionY - boss.PositionY);
        var packet = new CharacterMoveOut
        {
            MovementType = CharacterMovementType.MOB_SKILL, Argument = (byte)move.Slot, Rotation = (byte)(boss.Rotation / 5), Vid = boss.Vid,
            PositionX = boss.PositionX, PositionY = boss.PositionY, Time = ServerClock.WireMilliseconds(ctx.TotalElapsed),
            Duration = (uint)(move.HitAfter * 1000)
        };
        foreach (var entity in boss.NearbyEntities)
        {
            if (entity is PlayerEntity player) player.Connection.Send(packet);
        }
    }

    private void Land(MonsterEntity boss, BossClock clock, BossMove move, TickContext ctx)
    {
        var reach = ReachOf(boss, move);
        var all = Copy.EntityList;
        _struck.Clear();
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i] is PlayerEntity player && Reached(boss, player, reach)) _struck.Add(player);
        }

        PlayerEntity? farthest = null;
        var far = -1L;
        var plus = clock.Band(boss)?.LifePlus?.GetValueOrDefault(move.Id) ?? 0;
        for (var i = 0; i < _struck.Count && !boss.Dead; i++)
        {
            var player = _struck[i];
            long dx = player.PositionX - boss.PositionX, dy = player.PositionY - boss.PositionY, d = dx * dx + dy * dy;
            if (d > far) (farthest, far) = (player, d);
            Strike(boss, clock, move, plus, player, ctx);
        }

        if (move.ThenFarthest && farthest is { Dead: false } && !boss.Dead) boss.Target = farthest;
        _struck.Clear();
    }

    private void Strike(MonsterEntity boss, BossClock clock, BossMove move, double plus, PlayerEntity player, TickContext ctx)
    {
        var job = player.Player.PlayerClass.GetClass();
        var matches = (clock.First == job ? 1 : 0) + (clock.Second == job ? 1 : 0) + (clock.Sex == player.Player.PlayerClass.GetGender() ? 1 : 0);
        var share = Draw(move.LifePercent) + plus + matches * Draw(move.Match?.LifePercent);
        var amount = (int)Math.Min(int.MaxValue, Draw(move.Damage) + player.GetPoint(EPoint.MAX_HP) * share / 100);
        var (skill, type) = move.Kind switch
        {
            "magic" => (ESkillType.MAGIC, API.Game.Types.Combat.EDamageType.MAGIC),
            "ranged" => (ESkillType.RANGE, API.Game.Types.Combat.EDamageType.RANGE),
            _ => (ESkillType.MELEE, API.Game.Types.Combat.EDamageType.MELEE)
        };
        var dealt = player.Damage(boss, type, MonsterSkillCaster.Resisted(skill, boss, player, amount)); // the ordinary way from here on
        if (player.Dead) return;

        // thrown first, then stunned; the push stops before a wall, safe ground and the entry of his place
        if (move.Throw > 0 && dealt > 0)
        {
            var units = (int)(move.Throw * 100);
            int fromX = boss.PositionX, fromY = boss.PositionY;
            if (move.ThrowToBoss)
            {
                units = Math.Min(units, (int)MathUtils.Distance(boss.PositionX, boss.PositionY, player.PositionX, player.PositionY) - 100);
                (fromX, fromY) = (2 * player.PositionX - boss.PositionX, 2 * player.PositionY - boss.PositionY); // away from the mirror of the boss
            }

            if (player.Push(fromX, fromY, units, now: ctx.Timestamp)) player.Thrown();
        }

        var stun = Draw(move.Stun) + matches * Draw(move.Match?.Stun);
        if (stun > 0 && dealt >= 0 && !player.IsStunned && !player.IsImmune(Entity.ImmuneStun)) player.StartStun(TimeSpan.FromSeconds(stun), boss);
    }
}
