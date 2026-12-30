using System.Buffers.Binary;
using Microsoft.Extensions.Logging;
using Pallasite.API.Packets;
using Pallasite.Game.World;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence;
using Pallasite.API.Extensions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Core.Utils;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

#pragma warning disable CA5394 // the DI's Random: SecureRandom (crypto) in production, a fixed one in tests (S1-81)

namespace Pallasite.Game.Skills;

/// <summary>
/// The damage of the attack skills. The server decides everything: a skill hits only after it was used (the cast pays,
/// waits and says how many hits it allows), only the victims it can reach, and every number comes from the table's
/// formulas, parsed once (<see cref="SkillProgram"/>), and from the points of the two sides.
/// </summary>
public partial class PlayerSkills
{
    private const ESkillFlags DamageFlags = ESkillFlags.ATTACK | ESkillFlags.USE_MELEE_DAMAGE | ESkillFlags.USE_MAGIC_DAMAGE;


    /// <summary>Adds a row for each wait still over <see cref="SkillsOptions.CooldownSaveSeconds"/> seconds</summary>
    internal void AppendCooldowns(List<AffectData> rows)
    {
        if (_cooldownExpiry.Count == 0) return;
        var now = _player.ClockMs;
        foreach (var (skill, expiry) in _cooldownExpiry)
        {
            var left = (int)Math.Ceiling((expiry - now) / 1000);
            if (left > _skillsOptions.CooldownSaveSeconds) rows.Add(new AffectData(SavedAffectRows.CooldownBase + (uint)skill, 0, 0, 0, left, 0));
        }
    }

    /// <summary>A wait saved at the last logout goes on from what was left; one for a skill that does not exist is dropped</summary>
    internal void RestoreCooldown(uint skill, int seconds)
    {
        if (skill is 0 or > byte.MaxValue || seconds <= 0) return;
        _cooldownExpiry[(ESkill)skill] = _player.ClockMs + Math.Min(seconds, 3600) * 1000.0;
    }

    private readonly Dictionary<ESkill, SkillCast> _casts = new();
    private readonly List<Entity> _victims = new(16);

    /// <summary>The last use of an attack skill: what its hits may still do</summary>
    internal sealed class SkillCast
    {
        private readonly List<(uint Vid, int Count)> _targets = new(8);

        public SkillData Proto { get; private set; } = null!;

        /// <summary>Where the user stood when the cast began, before a skill that ends behind its victim moved him: the ambush is judged from here</summary>
        public (int X, int Y) From { get; set; }
        public double K { get; private set; }
        public bool GrandMaster { get; private set; }

        /// <summary>The server clock (ms) after which the cast's hits do not count; 0: they never end</summary>
        public double ExpiresMs { get; private set; }

        /// <summary>When the cast began on the server clock (ms), and how long its hits count after that (0: they always do)</summary>
        public double StartedMs { get; private set; }

        public int WindowMs { get; private set; }

        /// <summary>Shots (Shoot packets) of this use so far, and the most its level gives (int.MaxValue: the hits' budget alone)</summary>
        public int Shots { get; set; }

        public int MaxShots { get; set; } = int.MaxValue;

        private readonly List<(uint Vid, int Total)> _volley = new(4);

        /// <summary>The volley's one hit on this victim, rolled on the first arrow that lands on it (-1: none yet): its arrows take their shares of it</summary>
        public int VolleyOf(uint vid)
        {
            foreach (var (victim, total) in _volley)
            {
                if (victim == vid) return total;
            }

            return -1;
        }

        public void SetVolley(uint vid, int total) => _volley.Add((vid, total));

        /// <summary>The skill's own effect (poison, stun, ...) was rolled for this volley already</summary>
        public bool EffectsRolled { get; set; }

        /// <summary>Hits it may still land, over every victim</summary>
        public int HitsLeft { get; set; }

        /// <summary>The victim the skill was aimed at: the others take the table's lower share</summary>
        public uint MainVid { get; set; }

        public bool Used { get; private set; }

        /// <summary>The victims of the chain lightning struck so far, and how many it may still strike</summary>
        public int Chain { get; set; }

        public int ChainMax { get; set; }

        /// <summary>Which use of the skill this is: what a use left for later ends when the skill is used again</summary>
        public int Use { get; private set; }

        public bool Has(uint vid)
        {
            foreach (var (target, _) in _targets)
            {
                if (target == vid) return true;
            }

            return false;
        }

        /// <summary>The most different victims; a hit on one more is refused</summary>
        private int _maxTargets = int.MaxValue;

        public void Start(SkillData proto, double k, bool grandMaster, double expiresMs, uint mainVid, int hits,
            int maxTargets, double startedMs = 0, int windowMs = 0)
        {
            (StartedMs, WindowMs) = (startedMs, windowMs);
            _maxTargets = maxTargets;
            Proto = proto;
            K = k;
            GrandMaster = grandMaster;
            ExpiresMs = expiresMs;
            HitsLeft = proto.MaxHit > 0 ? proto.MaxHit : hits; // never unlimited
            MainVid = mainVid;
            Used = true;
            Chain = 0;
            ChainMax = 0;
            Shots = 0;
            MaxShots = int.MaxValue;
            _volley.Clear();
            EffectsRolled = false;
            Use++;
            _targets.Clear();
        }

        /// <summary>A use that comes before the cooldown ended allows no more hits (the original's anti-abuse)</summary>
        public void Stop() => HitsLeft = 0;

        /// <summary>Counts an attack packet on <paramref name="vid"/>; false past <paramref name="max"/> of them</summary>
        public bool CountTarget(uint vid, int max)
        {
            for (var i = 0; i < _targets.Count; i++)
            {
                if (_targets[i].Vid != vid) continue;
                if (_targets[i].Count >= max) return false;
                _targets[i] = (vid, _targets[i].Count + 1);
                return true;
            }

            if (_targets.Count >= _maxTargets) return false;
            _targets.Add((vid, 1));
            return true;
        }
    }

    /// <summary>
    /// The skills the client fires with a shot (the Shoot packet) and not with an attack packet, as the original
    /// tells them: the archer's (each also spends an arrow) and the magic ones that fly
    /// </summary>
    internal static bool IsShotSkill(ESkill skill) => skill is ESkill.REPETITIVE_SHOT or ESkill.ARROW_SHOWER
        or ESkill.FIRE_ARROW or ESkill.POISON_ARROW or ESkill.HORSE_WILD_ATTACK_RANGE or ESkill.DARK_STRIKE
        or ESkill.SPIRIT_STRIKE or ESkill.FLYING_TALISMAN or ESkill.LIGHTNING_THROW or ESkill.SWORD_STRIKE
        or ESkill.POISONOUS_CLOUD or ESkill.DARK_ORB or ESkill.DISPEL or ESkill.LIGHTNING_CLAW;

    /// <summary>The shot skills that are not the archer's: thrown by hand or by magic, with no bow and no arrow (the sura's, the shaman's, the warrior's sword strike and the ninja's poisonous cloud)</summary>
    private static readonly ESkill[] ThrownSkills =
    [
        ESkill.DARK_STRIKE, ESkill.SPIRIT_STRIKE, ESkill.FLYING_TALISMAN, ESkill.LIGHTNING_THROW, ESkill.SWORD_STRIKE, ESkill.POISONOUS_CLOUD,
        ESkill.DARK_ORB, ESkill.DISPEL, ESkill.LIGHTNING_CLAW,
    ];

    /// <summary>
    /// How far the widest thrown skill he knows reaches (what <see cref="PlayerEntity.AcceptSkillTarget"/> accepts: its range and the margin of 49, or the view
    /// for a range of 0), 0 when he knows none. The client names the target before it uses the skill, so the skill is not known yet: the widest of those he
    /// knows is the bound, and the use asks the exact one again. A walk over nine skills, no allocation, only when a target is named
    /// </summary>
    internal int ThrownReach()
    {
        var reach = 0;
        foreach (var id in ThrownSkills)
        {
            if (!_skills.TryGetValue(id, out var known) || known.Level == ESkillLevel.UNLEARNED || _skillManager.GetSkill(id) is not { } proto) continue;
            reach = Math.Max(reach, proto.TargetRange > 0 ? proto.TargetRange + 49 : Entity.VIEW_DISTANCE);
        }

        return reach;
    }

    internal static bool UsesArrow(ESkill skill) => skill is ESkill.REPETITIVE_SHOT or ESkill.ARROW_SHOWER
        or ESkill.FIRE_ARROW or ESkill.POISON_ARROW or ESkill.HORSE_WILD_ATTACK_RANGE;

    /// <summary>The skills that hit around the one who uses them, with no packet of their own: they never use an attack packet</summary>
    private static bool HitsAtOnce(SkillData proto) =>
        (proto.Flags & ESkillFlags.SELF_ONLY) != 0 && (proto.Flags & DamageFlags) != 0;

    /// <summary>
    /// The skill was just used (paid, cooldown running): opens its cast, so its hits can follow. A skill that hits
    /// around the one who used it hits now.
    /// </summary>
    internal void OpenCast(ESkill skillId, SkillData proto, int level, bool grandMaster, int cooldownMs, uint target, (int X, int Y)? from = null)
    {
        if ((proto.Flags & DamageFlags) == 0) return;

        if (!_casts.TryGetValue(skillId, out var cast)) _casts[skillId] = cast = new SkillCast();
        var now = _player.ClockMs;
        var grade = _skills.TryGetValue(skillId, out var owned) ? (int)owned.MasterType : 0;
        var power = SkillFormula.ClassSkillK(level, proto.MaxLevel);
        var shots = ProjectilesAt(skillId, power);
        // the row's time is of one pass of the motion: a skill that loops it (the double shot) shoots its last arrow one pass later for each arrow after the first
        var window = _motions?.WindowMs(skillId, grade) ?? _skillsOptions.CastWindowMs;
        if (window > 0 && shots is > 1 and < int.MaxValue) window += (int)((shots - 1) * Math.Max(0, _skillsOptions.ShotPassMs));
        cast.Start(proto, power, grandMaster,
            cooldownMs > 0 ? now + cooldownMs : 0, (proto.Flags & ESkillFlags.SELF_ONLY) != 0 ? _player.Vid : target,
            Math.Max(1, _skillsOptions.DefaultMaxHit), Math.Max(1, _skillsOptions.MaxTargetsPerCast),
            now, window);
        cast.From = from ?? (_player.PositionX, _player.PositionY);
        if (skillId == ESkill.LIGHTNING_CLAW) cast.ChainMax = ChainCount(level);
        // a new use starts with no target: the target named by the last cast does not carry over
        if (IsShotSkill(skillId)) _player.ForgetFlyTarget();
        cast.MaxShots = shots;
        // the arrows of the double shot are its own count, whatever the table's hits say (a 1 there is the whole volley's one hit)
        if (SharesDamage(skillId)) cast.HitsLeft = Math.Max(cast.HitsLeft, cast.MaxShots);

        if (HitsAtOnce(proto)) HitAround(cast, _player, _player);
        else HitHiddenAround(cast);
    }

    /// <summary>
    /// The sword spin: an area all round its user, whose victims the client names (an attack packet each, the data gives it no splash flag). The client
    /// does not know a hidden player, so it never names him, and the area would pass over him. The server adds the hidden players within the skill's
    /// range of the user, by the same rules as for anybody else (<see cref="PlayerEntity.CanHurt"/>: range, PvP, duel, safe zone), when the skill is
    /// used. Nobody there: nothing happens, and the user learns nothing. A player who is not hidden is left to his client's packets, as always. Only
    /// this skill is known to be a circle round the user; the blows in front of him must not find somebody behind him, so the others are left out.
    /// </summary>
    private void HitHiddenAround(SkillCast cast)
    {
        var proto = cast.Proto;
        if (proto.Id != ESkill.SWORD_SPIN || proto.SkillType != ESkillType.MELEE || proto.SplashRange == 0 || (proto.Flags & ESkillFlags.SELF_ONLY) != 0)
        {
            return; // a skill the server spreads itself (SELF_ONLY) already walks everyone near
        }

        _victims.Clear();
        var range = (long)proto.SplashRange;
        foreach (var other in _player.NearbyEntities)
        {
            if (other is PlayerEntity { Hidden: true } hidden && hidden != _player && hidden.IsHiddenFrom(_player) && !hidden.Dead &&
                MathUtils.DistanceApprox(hidden.PositionX - _player.PositionX, hidden.PositionY - _player.PositionY) <= range &&
                _player.CanHurt(hidden))
            {
                _victims.Add(hidden);
            }
        }

        for (var i = 0; i < _victims.Count && cast.HitsLeft > 0 && !_player.Dead; i++) HitOne(cast, _victims[i], false);
        _victims.Clear();
    }

    /// <summary>
    /// The double shot: the table's one hit is the whole volley, so every arrow of the cast lands and takes its share of it
    /// (<see cref="SharedShare"/>)
    /// </summary>
    private static bool SharesDamage(ESkill skill) => skill == ESkill.REPETITIVE_SHOT;

    /// <summary>The arrows of the double shot when the settings do not say</summary>
    private const string DoubleShotArrows = "2 + floor(6 * k)";

    /// <summary>
    /// An arrow's share of the volley's one hit (rolled once, with the table's formula, the resistance and the scratch rule): the hit divided by the
    /// arrows, and the remainder one point at a time to the first arrows, so the shares of a full volley add up to the hit exactly. A hit smaller than
    /// the arrows leaves the last arrows with 0 (they land and do nothing). An arrow that does not land loses its share
    /// </summary>
    internal static int SharedShare(int total, int arrows, int index) => arrows <= 1 ? total : total / arrows + (index < total % arrows ? 1 : 0);

    /// <summary>How many victims the chain lightning of this skill level strikes: the count of the highest step reached</summary>
    private int ChainCount(int level)
    {
        var best = -1;
        var count = 0;
        foreach (var (from, victims) in _skillsOptions.ChainLightningSteps)
        {
            if (from <= level && from > best)
            {
                best = from;
                count = victims;
            }
        }

        return count;
    }

    private long _muyeongEvent = -1;

    /// <summary>
    /// The Muyeong is on: from now on, after a first short wait and then every few seconds, it hits one victim of the
    /// ones around its user (chosen at random among those it may hurt), with no attack packet and no wait of its own.
    /// It ends with its affect: used again, out of SP or time, or its user gone.
    /// </summary>
    private void StartMuyeong(SkillData proto, int level, bool grandMaster)
    {
        if (_muyeongEvent >= 0) _player.Events.CancelEvent(_muyeongEvent);
        var interval = TimeSpan.FromMilliseconds(Math.Max(100, _skillsOptions.MuyeongPulseMs));
        _muyeongEvent = _player.Events.EnqueueEvent(() =>
        {
            if (_player.Map is null || _player.Dead || !_player.HasAffect((uint)ESkill.FLAME_SPIRIT))
            {
                _muyeongEvent = -1;
                return TimeSpan.Zero;
            }

            StrikeOnItsOwn(proto, level, grandMaster);
            return interval;
        }, TimeSpan.FromMilliseconds(Math.Max(100, _skillsOptions.MuyeongFirstPulseMs)));
    }

    private void StrikeOnItsOwn(SkillData proto, int level, bool grandMaster)
    {
        var range = (long)_skillsOptions.MuyeongRange;
        _victims.Clear();
        foreach (var other in _player.NearbyEntities)
        {
            if (other is Entity entity && entity != _player && _player.CanHurt(entity) &&
                MathUtils.DistanceApprox(entity.PositionX - _player.PositionX, entity.PositionY - _player.PositionY) <= range)
            {
                _victims.Add(entity);
            }
        }

        var victim = _victims.Count == 0 ? null : _victims[_player.Random.Next(_victims.Count)];
        _victims.Clear();
        if (victim is null) return;

        // each strike has the budget of a new cast: it is the skill's own, not the user's attack
        OpenCast(ESkill.FLAME_SPIRIT, proto, level, grandMaster, 0, victim.Vid);
        HitAround(_casts[ESkill.FLAME_SPIRIT], victim, victim);
    }

    /// <summary>
    /// A hit of <paramref name="skillId"/> on <paramref name="victim"/>, from an attack packet or a shot: false if
    /// nothing was done. Refused, with nothing counted, when the skill was not used, its cast ended or has no hits
    /// left, the packet is of the wrong kind for the skill, the victim is out of the skill's reach or may not be hurt.
    /// Past those checks every victim hit, the one of the packet or shot and the ones around it, takes a hit of the
    /// cast's budget and one of <see cref="SkillsOptions.HitsPerTarget"/> (1 by default) on that victim, and a cast
    /// reaches <see cref="SkillsOptions.MaxTargetsPerCast"/> victims at most.
    /// </summary>
    internal bool HitWithSkill(ESkill skillId, IEntity victim, bool byShot)
    {
        ArgumentNullException.ThrowIfNull(victim);
        if (_skillManager.GetSkill(skillId) is not { } proto || (proto.Flags & DamageFlags) == 0 ||
            proto.Type == ESkillCategoryType.PASSIVE_SKILLS)
        {
            return false;
        }

        if (_player.CannotUse(skillId) || (int)GetSkillLevel(skillId) == 0 ||
            !_casts.TryGetValue(skillId, out var cast) || !cast.Used || cast.HitsLeft == 0 ||
            IsShotSkill(skillId) != byShot || HitsAtOnce(proto) || IsChargeSkill(skillId) ||
            skillId == ESkill.FLAME_SPIRIT)
        {
            return false;
        }

        var now = _player.ClockMs;
        if (cast.WindowMs > 0 && now - cast.StartedMs > cast.WindowMs) return false;
        if (cast.ExpiresMs > 0 && now > cast.ExpiresMs) return false;

        // each target of a shot is the one the skill was used on, for the share of the victims around it
        if (byShot) cast.MainVid = victim.Vid;

        if (!_player.CanHurt(victim) || !_player.AcceptSkillTarget(proto, victim)) return false;

        ItemInstance? arrows = null;
        if (byShot && UsesArrow(skillId) && !_player.TryGetBowAndArrows(out _, out _, out arrows)) return false;

        var hit = HitAround(cast, (Entity)victim, victim);
        if (hit && arrows is not null) _player.SpendArrow(arrows);
        return hit;
    }

    /// <summary>
    /// The skill's damage on <paramref name="center"/>, and on everyone of its splash range around it for a skill that
    /// splashes. Each victim takes one of the cast's hits; none left, no more victims.
    /// </summary>
    private bool HitAround(SkillCast cast, Entity center, IEntity mainTarget)
    {
        var proto = cast.Proto;
        if (SkillProgram.For(proto).Point is null)
        {
            if (_logger.IsEnabled(LogLevel.Warning)) _logger.LogWarning("Skill {Skill} has a formula that does not parse", proto.Id);
            return false;
        }

        var any = false;
        if ((proto.Flags & ESkillFlags.SPLASH) == 0)
        {
            return center != _player && HitOne(cast, center, mainTarget.Vid == cast.MainVid);
        }

        // the victims first: a hit that kills changes the lists the loop would read
        _victims.Clear();
        if (center != _player) _victims.Add(center);
        var range = (long)proto.SplashRange;
        foreach (var other in _player.NearbyEntities) // the ones the user sees: a monster has no list of its own
        {
            if (other is not Entity entity || entity == _player || entity == center) continue;
            if (MathUtils.DistanceApprox(entity.PositionX - center.PositionX, entity.PositionY - center.PositionY) <= range)
            {
                _victims.Add(entity);
            }
        }

        for (var i = 0; i < _victims.Count && cast.HitsLeft > 0 && !_player.Dead; i++)
        {
            var victim = _victims[i];
            if (victim != center && !_player.CanHurt(victim)) continue;
            any |= HitOne(cast, victim, victim.Vid == cast.MainVid);
        }

        _victims.Clear();
        return any;
    }

    /// <summary>
    /// The chain lightning leaps on: shortly after a victim was struck, one more is looked for around it (the ones the
    /// user sees, close to it, that it may hurt and that were not struck yet; one of them at random) and takes the next,
    /// weaker hit. The leaps are the cast's own: they count its budget, but need no packet.
    /// </summary>
    private void ChainFrom(SkillCast cast, Entity from)
    {
        cast.Chain++;
        var use = cast.Use;
        var delay = TimeSpan.FromMilliseconds(Math.Max(1, _skillsOptions.ChainLightningDelayMs));
        _player.Events.EnqueueEvent(() =>
        {
            if (cast.Use != use || cast.HitsLeft <= 0 || _player.Map is null || _player.Dead || from.Map != _player.Map)
            {
                return TimeSpan.Zero;
            }

            var range = (long)_skillsOptions.ChainLightningRange;
            _victims.Clear();
            foreach (var other in _player.NearbyEntities)
            {
                if (other is Entity entity && entity != _player && !cast.Has(entity.Vid) && _player.CanHurt(entity) &&
                    MathUtils.DistanceApprox(entity.PositionX - from.PositionX, entity.PositionY - from.PositionY) <= range)
                {
                    _victims.Add(entity);
                }
            }

            var next = _victims.Count == 0 ? null : _victims[_player.Random.Next(_victims.Count)];
            _victims.Clear();
            if (next is not null) HitOne(cast, next, false);
            return TimeSpan.Zero;
        }, delay);
    }

    /// <summary>One victim: takes a hit of the cast, the damage, and what the skill leaves on it</summary>
    private bool HitOne(SkillCast cast, Entity victim, bool main)
    {
        var proto = cast.Proto;
        var program = SkillProgram.For(proto);
        var flags = proto.Flags;
        if (proto.Type == ESkillCategoryType.LYCAN_SKILLS && !HoldsClaw()) return false; // taken off since the cast: nothing lands
        var player = _player;
        var random = player.Random;
        if (victim.Dead || program.Point is null || player.Dead) return false; // a user killed in the middle of his skill (a reflection) neither hits nor kills any more
        player.EndStealth(); // each hit of a cast shows him, also the later shots, the leaps of a chain and the second use of a charge

        // the budget over all, and the packets on this victim and the victims of the cast: also the ones around the
        // victim of a packet (the cast's count, not the packet's)
        if (cast.HitsLeft <= 0 ||
            !cast.CountTarget(victim.Vid, Math.Max(_skillsOptions.HitsPerTarget.GetValueOrDefault((byte)proto.Id, 1),
                SharesDamage(proto.Id) ? cast.MaxShots : 1)))
        {
            return false;
        }

        cast.HitsLeft--;

        var variables = BuildVariables(cast.K) with
        {
            MaxHp = victim.GetPoint(EPoint.MAX_HP), MaxSp = victim.GetPoint(EPoint.MAX_SP), Atk = 0, Chain = cast.Chain
        };

        // the table says by how much the hit pierces the defence or the victim's evasion
        var ignoreDefence = (flags & ESkillFlags.PENETRATE) != 0 && RollsWithin(program.Point2, variables, 100);
        var ignoreRating = (flags & ESkillFlags.IGNORE_TARGET_RATING) != 0 && RollsWithin(program.Point2, variables, 100);

        var weapon = player.WornWeapon();
        double wep = 0;
        if (weapon is not null && weapon.IsType(EItemType.WEAPON))
        {
            wep = Between(random, weapon.Values[3], weapon.Values[4]) + weapon.Values[5];
        }

        variables = variables with { Ar = player.AttackRating(victim, ignoreRating), Wep = wep }; // Mwep comes with BuildVariables
        if ((flags & ESkillFlags.USE_MELEE_DAMAGE) != 0)
        {
            variables = variables with { Atk = CanHitInMelee(weapon) ? player.MeleeSkillBase(victim, ignoreRating) : 0 };
        }
        else if ((flags & ESkillFlags.USE_ARROW_DAMAGE) != 0)
        {
            variables = variables with
            {
                Atk = player.TryGetBowAndArrows(out var bow, out var arrow, out _)
                    ? player.SkillArrowDamage(victim, bow, arrow)
                    : 0
            };
        }

        var formula = cast.GrandMaster ? program.Master : program.Point;
        if (formula is null || !formula.TryEvaluate(variables, random, out var amount)) return false;

        var damage = -(int)amount;
        damage = ProfessionAdjust(proto, damage, victim, weapon, cast.From);
        damage = SkillDamage.BattleDamage(damage, random);
        if (program.SplashAdjust is { } adjust && adjust.TryEvaluate(variables, random, out var share))
        {
            damage = SkillDamage.Around(damage, main, share);
        }

        damage = Mitigate(proto, damage, victim, weapon, ignoreDefence);
        damage = Entity.SkillElementResist(damage, flags, victim);
        // the one place a skill's hit on a player is settled: every kind of skill hit passes here (poison and fire left behind are not touched)
        if (victim is PlayerEntity defender && _skillsOptions.WardAndBoost.Enabled) damage = WardedAndBoosted(damage, proto.Id, defender);
        var shares = 1;
        if (SharesDamage(proto.Id))
        {
            // the one hit is rolled on the first arrow that lands on each victim (its own defence, resistance and element); each arrow takes
            // the share of its place in the volley
            shares = cast.MaxShots;
            var total = cast.VolleyOf(victim.Vid);
            if (total < 0) cast.SetVolley(victim.Vid, total = damage);
            damage = SharedShare(total, shares, Math.Max(0, cast.Shots - 1));
            if (damage == 0) return true; // the hit was smaller than the arrows: this one lands and does nothing
        }

        var type = proto.SkillType switch
        {
            ESkillType.MELEE => EDamageType.MELEE,
            ESkillType.RANGE => EDamageType.RANGE,
            ESkillType.MAGIC => EDamageType.MAGIC,
            _ => EDamageType.NONE
        };
        if ((flags & ESkillFlags.COMPUTE_MAGIC_DAMAGE) != 0) type = EDamageType.MAGIC;

        int dealt;
        player.HitShares = shares; // a piercing arrow adds its share of the defence only
        player.HitCritical = proto.Id is ESkill.SHRED or ESkill.WOLF_CLAW ? LycanSkills.Critical : 0;
        try
        {
            dealt = victim.Damage(player, type, damage);
        }
        finally
        {
            player.HitShares = 1;
            player.HitCritical = 0;
        }

        if (dealt < 0) return true; // refused (a zone, a duel): the hit was spent

        // what the hit leaves on the victim is rolled once for a volley: on the first arrow that lands (the life and spirit taken follow the damage of each arrow)
        Absorb(flags, program, variables, dealt);
        if (!victim.Dead && (shares == 1 || !cast.EffectsRolled))
        {
            cast.EffectsRolled = true;
            Afflict(cast, program, variables, victim, main);
            AfflictOfTheWolf(cast, victim);
        }
        if (proto.Id == ESkill.LIGHTNING_CLAW && cast.Chain < cast.ChainMax) ChainFrom(cast, victim);
        return true;
    }

    private bool HoldsClaw() =>
        _player.WornWeapon() is { } worn && worn.IsType(EItemType.WEAPON) && worn.Subtype == (byte)EWeaponType.CLAW;

    /// <summary>Whether a melee skill's attack has anything to hit with: bare hands or a weapon that fights close</summary>
    private static bool CanHitInMelee(ItemData? weapon) =>
        weapon is null || weapon.IsType(EItemType.WEAPON) && (EWeaponType)weapon.Subtype is EWeaponType.SWORD
            or EWeaponType.DAGGER or EWeaponType.TWO_HANDED or EWeaponType.BELL or EWeaponType.FAN
            or EWeaponType.MOUNT_SPEAR or EWeaponType.CLAW;

    private static int Between(Random random, int a, int b) => random.Next(Math.Min(a, b), Math.Max(a, b) + 1);

    /// <summary>Rolls 1 to <paramref name="die"/> and checks it against the formula's value (a percentage)</summary>
    private bool RollsWithin(CompiledFormula? formula, in SkillFormulaVariables variables, int die) =>
        formula is not null && formula.TryEvaluate(variables, _player.Random, out var chance) &&
        _player.Random.Next(1, die + 1) <= (int)chance;

    /// <summary>The ambush hurts more from behind, and a dagger's fast attack more than other weapons'</summary>
    private int ProfessionAdjust(SkillData proto, int damage, Entity victim, ItemData? weapon, (int X, int Y) from)
    {
        var dagger = weapon is not null && weapon.IsType(EItemType.WEAPON) && weapon.Subtype == (byte)EWeaponType.DAGGER;
        switch (proto.Id)
        {
            case ESkill.AMBUSH:
                return (int)(damage * SkillDamage.AmbushAdjust(
                    SkillDamage.AmbushAngle(from.X, from.Y, victim.PositionX, victim.PositionY, victim.Rotation), dagger,
                    _skillsOptions.AmbushBehindAngle, _skillsOptions.AmbushBehindAdjust, _skillsOptions.AmbushOtherAdjust,
                    _skillsOptions.AmbushDaggerAddition));
            case ESkill.FAST_ATTACK when dagger:
                return (int)(damage * _skillsOptions.FastAttackDaggerAdjust);
            default:
                return damage;
        }
    }

    /// <summary>The victim's resistance and defence against the kind of skill (see <see cref="SkillDamage.Mitigate"/>)</summary>
    private int Mitigate(SkillData proto, int damage, Entity victim, ItemData? weapon, bool ignoreDefence)
    {
        damage += _player.PartyBonus; // the attacker's role: added to melee, bow and magic damage, as to a plain hit (0 without the role)
        switch (proto.SkillType)
        {
            case ESkillType.MELEE:
                var resist = weapon is not null && weapon.IsType(EItemType.WEAPON)
                    ? (EWeaponType)weapon.Subtype switch
                    {
                        EWeaponType.SWORD => EPoint.RESIST_SWORD,
                        EWeaponType.TWO_HANDED => EPoint.RESIST_TWO_HANDED,
                        EWeaponType.DAGGER => EPoint.RESIST_DAGGER,
                        EWeaponType.BELL => EPoint.RESIST_BELL,
                        EWeaponType.FAN => EPoint.RESIST_FAN,
                        EWeaponType.CLAW => EPoint.RESIST_CLAW,
                        _ => (EPoint?)null
                    }
                    : null;
                return SkillDamage.Mitigate(damage, ESkillType.MELEE, resist is { } point ? Entity.Resist(victim, point) : 0,
                    (int)victim.GetPoint(EPoint.DEFENCE_GRADE), ignoreDefence);
            case ESkillType.RANGE:
                return SkillDamage.Mitigate(damage, ESkillType.RANGE, Entity.Resist(victim, EPoint.RESIST_BOW), 0, true);
            case ESkillType.MAGIC:
                return SkillDamage.Mitigate(_player.CalculateAttackBonus(victim, damage), ESkillType.MAGIC,
                    Entity.Resist(victim, EPoint.RESIST_MAGIC), 0, true);
            default:
                return damage;
        }
    }

    /// <summary>A skill that absorbs gives its user a share of the damage as HP or SP</summary>
    private void Absorb(ESkillFlags flags, SkillProgram program, in SkillFormulaVariables variables, int dealt)
    {
        if ((flags & (ESkillFlags.HP_ABSORB | ESkillFlags.SP_ABSORB)) == 0 ||
            program.Point2 is not { } formula || !formula.TryEvaluate(variables, _player.Random, out var percent))
        {
            return;
        }

        var share = SkillDamage.AbsorbShare(dealt, (int)percent);
        if ((flags & ESkillFlags.HP_ABSORB) != 0)
        {
            var before = _player.Health;
            _player.Health = Math.Min(_player.GetPoint(EPoint.MAX_HP), _player.Health + share);
            _player.SendPointChange(EPoint.HP, _player.Health - before);
        }

        if ((flags & ESkillFlags.SP_ABSORB) != 0)
        {
            var before = _player.Mana;
            _player.Mana = Math.Min(_player.GetPoint(EPoint.MAX_SP), _player.Mana + share);
            _player.SendPointChange(EPoint.SP, _player.Mana - before);
        }
    }

    /// <summary>What the skill leaves on a victim that survived: stun, slow, fire, poison, the stun of a blow that throws</summary>
    internal void Afflict(SkillCast cast, SkillProgram program, in SkillFormulaVariables variables, Entity victim, bool main)
    {
        var flags = cast.Proto.Flags;
        var random = _player.Random;
        var options = _skillsOptions;
        var interval = TimeSpan.FromSeconds(options.StatusIntervalSeconds);

        if ((flags & (ESkillFlags.ATTACK_SLOW | ESkillFlags.ATTACK_STUN | ESkillFlags.ATTACK_FIRE_COUNT |
                      ESkillFlags.ATTACK_POISON)) != 0 && program.Point2 is { } point2)
        {
            var amount = point2.Evaluate(variables, random);
            var duration = program.Duration2?.Evaluate(variables, random) ?? 0;

            if ((flags & ESkillFlags.ATTACK_STUN) != 0)
            {
                if (!victim.IsStunned && SkillDamage.Lands(amount, random.Next(1, 1001)) && !victim.IsImmune(Entity.ImmuneStun))
                {
                    victim.StartStun(TimeSpan.FromSeconds(duration));
                }
            }
            else if ((flags & ESkillFlags.ATTACK_SLOW) != 0)
            {
                if (!victim.IsSlowed && SkillDamage.Lands(amount, random.Next(1, 1001)) && !victim.IsImmune(Entity.ImmuneSlow))
                {
                    victim.StartSlow(TimeSpan.FromSeconds(duration), options.SlowPoints);
                }
            }
            else if ((flags & ESkillFlags.ATTACK_FIRE_COUNT) != 0)
            {
                // here the second formula is the damage of each burn, and the duration's is the chance (percent)
                if (random.Next(1, 101) <= duration)
                {
                    victim.StartDamageOverTime(EDamageType.FIRE, _player, amount, options.FireTicks, interval);
                }
            }
            else if (random.Next(1, 101) <= amount && PoisonTakes(_player, victim, options))
            {
                victim.StartDamageOverTime(EDamageType.POISON, _player, PoisonDamage(victim, options), options.PoisonTicks, interval);
            }
        }

        // a dispel: the buffs of the victim go
        if ((flags & ESkillFlags.REMOVE_GOOD_AFFECT) != 0 && program.Point2 is { } dispel &&
            dispel.TryEvaluate(variables, random, out var dispelPercent) && random.Next(1, 101) <= dispelPercent)
        {
            victim.RemoveGoodAffects();
        }

        // a blow that throws its victim sideways: each victim slides, the one it was aimed at is stunned too (one
        // that cannot move is not thrown)
        if ((flags & (ESkillFlags.CRUSH | ESkillFlags.CRUSH_LONG)) == 0 ||
            victim is MonsterEntity { Proto.AiFlag: var ai } && (ai & EAiFlags.NO_MOVE) != 0)
        {
            return;
        }

        Slide(victim, (flags & ESkillFlags.CRUSH_LONG) != 0);
        if (main && !victim.IsStunned && !victim.IsImmune(Entity.ImmuneStun))
        {
            victim.StartStun(TimeSpan.FromSeconds(options.CrushStunSeconds));
        }
    }

    /// <summary>What the Lycan's skills leave besides the table's: the bleeding of Shred, the claw's cut of the defence and the slow</summary>
    private void AfflictOfTheWolf(SkillCast cast, Entity victim)
    {
        if (victim.Dead) return;
        if (cast.Proto.Id == ESkill.WOLF_CLAW)
        {
            var (defence, speed) = LycanSkills.Claw(cast.K);
            victim.CutDefence(defence, LycanSkills.ClawTime);
            if (!victim.IsImmune(Entity.ImmuneSlow)) victim.StartSlow(LycanSkills.ClawTime, speed);
            return;
        }

        if (cast.Proto.Id == ESkill.SHRED) Bleed(victim, LycanSkills.BleedChance(cast.K));
    }

    /// <summary>Makes the victim bleed with a chance in percent (no draw for a chance of 0): once for a monster, and not for one far above</summary>
    private void Bleed(Entity victim, int chance)
    {
        if (chance <= 0 || victim.Dead || _player.Random.Next(1, 101) > chance) return;
        if (victim is MonsterEntity && (victim.BledBefore ||
                                        victim.GetPoint(EPoint.LEVEL) > _player.GetPoint(EPoint.LEVEL) + LycanSkills.BleedLevelsAbove)) return;
        var bite = LycanSkills.Bite(victim.GetPoint(EPoint.MAX_HP), (victim as MonsterEntity)?.Proto.Rank, _skillsOptions,
            (victim as PlayerEntity)?.GetBonus(EApplyType.BLEEDING_REDUCE) ?? 0);
        victim.StartBleeding(_player, bite, LycanSkills.BleedTicks, TimeSpan.FromSeconds(_skillsOptions.StatusIntervalSeconds));
    }

    /// <summary>
    /// Throws <paramref name="victim"/> away from the user, <see cref="SkillsOptions.CrushSlideLength"/> units (twice
    /// as far for a long one) or as far as the ground allows, and tells everyone who sees it. The slide is the server's,
    /// not the client's: a victim never ends up inside a wall or off the map.
    /// </summary>
    private void Slide(Entity victim, bool longOne) =>
        victim.Push(_player.PositionX, _player.PositionY,
            _skillsOptions.CrushSlideLength * (longOne ? _skillsOptions.CrushLongMultiplier : 1), alsoTell: _player);

    /// <summary>
    /// The bonuses of the worn items that poison, stun or slow the victim of a plain hit that left it alive: each is a chance (the bonus, in percent), and the
    /// effect is the skills' own (the poison of a skill: the level rule, once for a monster, the victim's reduction; the immunity flags of stun and slow; a stun or slow
    /// already on is not started again). Called on the hit only
    /// </summary>
    internal void AfflictByBonus(Entity victim)
    {
        var poison = _player.GetBonus(EApplyType.POISON_PCT);
        var stun = _player.GetBonus(EApplyType.STUN_PCT);
        var slow = _player.GetBonus(EApplyType.SLOW_PCT);
        Afflict(_player, victim, poison, stun, slow, _skillsOptions);
        Bleed(victim, _player.GetBonus(EApplyType.BLEEDING_PCT));
    }

    /// <summary>
    /// Poison, stun and slow of a plain hit, each with its chance in percent (no draw for a chance of 0): the same rules for what a player's items
    /// give and for what the monster table gives a monster's hit
    /// </summary>
    internal static void Afflict(Entity source, Entity victim, int poison, int stun, int slow, SkillsOptions options)
    {
        var random = source.Random;
        if (poison > 0 && random.Next(1, 101) <= poison && PoisonTakes(source, victim, options))
        {
            victim.StartDamageOverTime(EDamageType.POISON, source, PoisonDamage(victim, options), options.PoisonTicks, TimeSpan.FromSeconds(options.StatusIntervalSeconds));
        }

        if (stun > 0 && !victim.IsStunned && random.Next(1, 101) <= stun && !victim.IsImmune(Entity.ImmuneStun))
        {
            victim.StartStun(TimeSpan.FromSeconds(victim is MonsterEntity ? options.BonusStunMonsterSeconds : options.BonusStunSeconds), source);
        }

        if (slow > 0 && !victim.IsSlowed && random.Next(1, 101) <= slow && !victim.IsImmune(Entity.ImmuneSlow))
        {
            victim.StartSlow(TimeSpan.FromSeconds(options.BonusSlowSeconds), options.SlowPoints);
        }
    }

    private static bool PoisonTakes(Entity source, Entity victim, SkillsOptions options) =>
        !victim.IsPoisoned && !victim.PoisonedBefore &&
        SkillDamage.PoisonTakes((int)source.GetPoint(EPoint.LEVEL), (int)victim.GetPoint(EPoint.LEVEL),
            options.PoisonLevelChance, source.Random.Next(1, 101));

    private static int PoisonDamage(Entity victim, SkillsOptions options)
    {
        var rate = victim is MonsterEntity monster
            ? options.PoisonRateByRank.ElementAtOrDefault(monster.Proto.Rank)
            : options.PoisonRatePlayer - ((victim as PlayerEntity)?.GetBonus(EApplyType.POISON_REDUCE) ?? 0);
        return SkillDamage.PoisonPerTick(victim.GetPoint(EPoint.MAX_HP), rate);
    }
}
