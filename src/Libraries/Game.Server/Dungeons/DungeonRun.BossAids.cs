using Pallasite.API.Core.Timekeeping;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// The boss that stones and eggs hold up (docs/design/dungeons/dungeon-pieces.md, P15). Nothing is counted and kept: each blow walks the monsters that are
/// in the copy now, so one that is removed, comes back or stands up again cannot leave a number wrong. The walk allocates nothing (the enumerator of
/// a set is a struct, and the lists of the file are walked by index)
/// </summary>
internal sealed partial class DungeonRun
{
    internal static readonly TimeSpan LifeBackEvery = TimeSpan.FromSeconds(5);
    private ServerTimestamp _lastLifeBack;

    private DungeonPhase? Held => Phase >= 0 && File.PhaseList[Phase] is var phase && (phase.BossAids is not null || phase.Boss is not null) ? phase : null;

    /// <summary>How many times an aid counts now: each one standing, or each one the phase puts that is not</summary>
    private int Times(DungeonPhase phase, PhaseBossAid aid)
    {
        var standing = 0;
        foreach (var monster in _alive)
        {
            if (!monster.Dead && monster.Proto.Id == aid.Monster) standing++;
        }

        if (!aid.Fallen) return standing;
        var put = 0;
        for (var i = 0; i < phase.Spawn!.Count; i++)
        {
            if (phase.Spawn[i].Monster == aid.Monster) put += phase.Spawn[i].Count;
        }

        return Math.Max(0, put - standing);
    }

    /// <summary>Whether a blow does nothing to the boss now</summary>
    internal bool Shielded()
    {
        if (Held is not { } phase) return false;
        for (var i = 0; i < (phase.BossAids?.Count ?? 0); i++)
        {
            if (phase.BossAids![i].Shields && Times(phase, phase.BossAids![i]) > 0) return true;
        }

        return false;
    }

    /// <summary>What a blow of <paramref name="damage"/> takes from the boss</summary>
    internal int Taken(int damage, MonsterEntity? boss = null)
    {
        if (Held is not { } phase || damage <= 0) return damage;
        if (boss?.Moves?.Band(boss) is { TakenPercent: not 100 } band) damage = (int)Math.Clamp((long)damage * band.TakenPercent / 100, 1, int.MaxValue);
        var percent = 100L;
        for (var i = 0; i < (phase.BossAids?.Count ?? 0); i++)
        {
            var aid = phase.BossAids![i];
            if (aid.DefencePercent != 0) percent -= (long)aid.DefencePercent * Times(phase, aid);
        }

        return ByStrength(phase, (int)Math.Clamp(damage * Math.Clamp(percent, 10, 300) / 100, 1, int.MaxValue));
    }

    /// <summary>What a blow of the boss of <paramref name="damage"/> does</summary>
    internal int Dealt(int damage, MonsterEntity? boss = null)
    {
        if (Held is not { } phase || damage <= 0) return damage;
        if (boss?.Moves?.Band(boss) is { DamagePercent: not 100 } band) damage = (int)Math.Min(int.MaxValue, (long)damage * band.DamagePercent / 100);
        var percent = 100L;
        for (var i = 0; i < (phase.BossAids?.Count ?? 0); i++)
        {
            var aid = phase.BossAids![i];
            if (aid.DamagePercent != 0) percent += (long)aid.DamagePercent * Times(phase, aid);
        }

        return ByStrength(phase, (int)Math.Min(int.MaxValue, damage * Math.Clamp(percent, 10, 500) / 100));
    }

    /// <summary>P19: <c>strengthOf / (standing + 1)</c> times as much, for what he takes and what he deals; those standing of every such aid count together</summary>
    private int ByStrength(DungeonPhase phase, int damage)
    {
        int of = 0, standing = 0;
        for (var i = 0; i < (phase.BossAids?.Count ?? 0); i++)
        {
            var aid = phase.BossAids![i];
            if (aid.StrengthOf != 0) (of, standing) = (aid.StrengthOf, standing + Times(phase, aid));
        }

        return of == 0 ? damage : (int)Math.Clamp((long)damage * of / (standing + 1), 1, int.MaxValue);
    }

    private ServerTimestamp[] _lifeBackAt = []; // by the line of lifeBack of the phase

    private void BeginLifeBack(DungeonPhase phase, ServerTimestamp now)
    {
        _lifeBackAt = phase.LifeBack is { Count: > 0 } lines ? new ServerTimestamp[lines.Count] : [];
        Array.Fill(_lifeBackAt, now);
    }

    /// <summary>P18: each line by its own clock; the boss's line is changed by what stands and by the band of his life</summary>
    internal void GiveLinesLifeBack(TickContext ctx)
    {
        if (Now != Stage.Fighting || _lifeBackAt.Length == 0) return;
        var phase = File.PhaseList[Phase];
        for (var i = 0; i < _lifeBackAt.Length; i++)
        {
            var since = ctx.ElapsedSince(_lifeBackAt[i]).TotalSeconds;
            if (since < 1) continue; // never oftener than every second; until a changed line of the boss is due, its aids are counted on each tick (no allocation)
            var line = phase.LifeBack![i];
            var ofBoss = line.Monster == phase.Until.Vnum;
            long every = line.Every, percent = line.Percent;
            for (var a = 0; ofBoss && a < (phase.BossAids?.Count ?? 0); a++)
            {
                var aid = phase.BossAids![a];
                if (aid is { LifeBackSooner: 0, LifeBackPlus: 0 }) continue;
                var times = Times(phase, aid);
                (every, percent) = (every - (long)aid.LifeBackSooner * times, percent + (long)aid.LifeBackPlus * times);
            }

            if (since < every) continue;
            _lifeBackAt[i] = ctx.Timestamp;
            foreach (var monster in _alive)
            {
                if (monster.Proto.Id == line.Monster) Heal(monster, percent + (ofBoss ? monster.Moves?.Band(monster)?.LifeBackPlus ?? 0 : 0));
            }
        }
    }

    private static void Heal(MonsterEntity monster, long percent)
    {
        if (monster.Dead || monster.Health >= monster.MaxHealth) return;
        monster.Health = Math.Min(monster.MaxHealth, monster.Health + monster.MaxHealth * Math.Min(100, percent) / 100);
        foreach (var player in monster.TargetedBy) player.SendTarget();
    }

    private void GiveLifeBack(TickContext ctx)
    {
        if (Now != Stage.Fighting || Held is not { } phase || ctx.ElapsedSince(_lastLifeBack) < LifeBackEvery) return;
        _lastLifeBack = ctx.Timestamp;
        var percent = 0L;
        for (var i = 0; i < (phase.BossAids?.Count ?? 0); i++)
        {
            var aid = phase.BossAids![i];
            if (aid.LifeBackPercent != 0) percent += (long)aid.LifeBackPercent * Times(phase, aid);
        }

        if (percent <= 0) return;
        foreach (var boss in _alive)
        {
            if (boss.AidedBy == this) Heal(boss, percent);
        }
    }
}
