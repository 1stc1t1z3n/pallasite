using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using EnumsNET;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Skills;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Skills;
using Pallasite.Core.Utils;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.Game.Quest;
using static Pallasite.API.Game.Types.Skills.ESkillLevelUtils;

#pragma warning disable CA5394 // the DI's Random: SecureRandom (crypto) in production, a fixed one in tests (S1-81)

namespace Pallasite.Game.Skills;

public partial class PlayerSkills : IPlayerSkills
{
    private readonly ConcurrentDictionary<ESkill, Skill>
        _skills = new(); //todo: probably no need for concurrent variant

    private readonly Dictionary<ESkill, double> _cooldownExpiry = new();

    private readonly ILogger<PlayerSkills> _logger;
    private readonly PlayerEntity _player;
    private readonly IDbPlayerSkillsRepository _repository;
    private readonly ISkillManager _skillManager;
    private readonly SkillsOptions _skillsOptions;

    public const int SKILL_MAX_NUM = byte.MaxValue;
    public const ESkillLevel SKILL_MAX_LEVEL = ESkillLevel.PERFECT_MASTER_P;
    public const int SKILL_COUNT = 6;
    public const int JOB_MAX_NUM = 5;
    public const int SKILL_GROUP_MAX_NUM = 2;
    public const int MINIMUM_LEVEL = 5;
    public const int MINIMUM_LEVEL_SUB_SKILLS = 10;
    public const ESkillLevel MINIMUM_SKILL_LEVEL_UPGRADE = ESkillLevel.NORMAL17;

    #region Static Skill Data

#pragma warning disable CA1814 // no multi dimensional arrays - is okay here
    private static readonly ESkill[,,] SkillList = new ESkill[JOB_MAX_NUM, SKILL_GROUP_MAX_NUM, SKILL_COUNT]
#pragma warning restore CA1814
    {
        // Warrior
        {
            {
                ESkill.THREE_WAY_CUT, ESkill.SWORD_SPIN, ESkill.BERSERKER_FURY, ESkill.AURA_OF_THE_SWORD, ESkill.DASH,
                ESkill.LIFE
            },
            { ESkill.SHOCKWAVE, ESkill.BASH, ESkill.STUMP, ESkill.STRONG_BODY, ESkill.SWORD_STRIKE, ESkill.SWORD_ORB }
        },
        // Ninja
        {
            {
                ESkill.AMBUSH, ESkill.FAST_ATTACK, ESkill.ROLLING_DAGGER, ESkill.STEALTH, ESkill.POISONOUS_CLOUD,
                ESkill.INSIDIOUS_POISON
            },
            {
                ESkill.REPETITIVE_SHOT, ESkill.ARROW_SHOWER, ESkill.FIRE_ARROW, ESkill.FEATHER_WALK,
                ESkill.POISON_ARROW,
                ESkill.SPARK
            }
        },
        // Sura
        {
            {
                ESkill.FINGER_STRIKE, ESkill.DRAGON_SWIRL, ESkill.ENCHANTED_BLADE, ESkill.FEAR, ESkill.ENCHANTED_ARMOR,
                ESkill.DISPEL
            },
            {
                ESkill.DARK_STRIKE, ESkill.FLAME_STRIKE, ESkill.FLAME_SPIRIT, ESkill.DARK_PROTECTION,
                ESkill.SPIRIT_STRIKE,
                ESkill.DARK_ORB
            }
        },
        // Shaman
        {
            {
                ESkill.FLYING_TALISMAN, ESkill.SHOOTING_DRAGON, ESkill.DRAGON_ROAR, ESkill.BLESSING, ESkill.REFLECT,
                ESkill.DRAGON_AID
            },
            {
                ESkill.LIGHTNING_THROW, ESkill.SUMMON_LIGHTNING, ESkill.LIGHTNING_CLAW, ESkill.CURE, ESkill.SWIFTNESS,
                ESkill.ATTACK_UP
            }
        },
        // Lycan: one path, the second is empty
        {
            {
                ESkill.SHRED, ESkill.WOLF_BREATH, ESkill.WOLF_CLAW, ESkill.WOLF_POUNCE, ESkill.CRIMSON_WOLF_SOUL,
                ESkill.INDIGO_WOLF_SOUL
            },
            { default, default, default, default, default, default }
        }
    };

    private static readonly ImmutableArray<ESkill> PassiveSkillIds =
    [
        ESkill.LEADERSHIP,
        ESkill.COMBO,
        ESkill.MINING,
        ESkill.LANGUAGE_SHINSOO,
        ESkill.LANGUAGE_CHUNJO,
        ESkill.LANGUAGE_JINNO,
        ESkill.POLYMORPH,
        ESkill.HORSE_RIDING,
        ESkill.HORSE_SUMMON,
        ESkill.HORSE_WILD_ATTACK,
        ESkill.HORSE_CHARGE,
        ESkill.HORSE_ESCAPE,
        ESkill.HORSE_WILD_ATTACK_RANGE,
        ESkill.ADD_HP,
        ESkill.PENETRATION_RESISTANCE
    ];

    /// <summary>Every class skill of the four classes (the Lycan's are not here: what the four draw from stays as it was)</summary>
    internal static readonly ESkill[] ClassSkills = [.. SkillList.Cast<ESkill>().Where(s => s != 0 && !LycanSkills.Ids.Contains(s))];

    /// <summary>
    /// Whether any player can raise this skill: the ones of the classes and, of the passive ones, those that take points or have a
    /// book (<paramref name="hasBook"/>). Nothing in the server gives points for the horse skills yet.
    /// </summary>
    internal static bool CanBeLearned(SkillData proto, bool hasBook) => SkillList.Cast<ESkill>().Contains(proto.Id) ||
        PassiveSkillIds.Contains(proto.Id) && proto.Type == ESkillCategoryType.PASSIVE_SKILLS &&
        (hasBook || (proto.Flags & ESkillFlags.DISABLE_BY_POINT_UP) == 0);

    #endregion

    public PlayerSkills(ILogger<PlayerSkills> logger, PlayerEntity player, IDbPlayerSkillsRepository repository,
        ISkillManager skillManager, IOptions<SkillsOptions> skillsOptions, SkillMotions? motions = null)
    {
        ArgumentNullException.ThrowIfNull(skillsOptions);
        _logger = logger;
        _player = player;
        _repository = repository;
        _skillManager = skillManager;
        _skillsOptions = skillsOptions.Value;
        _motions = motions;
    }

    public async Task LoadAsync()
    {
        AssignDefaultActiveSkills();

        AssignDefaultPassiveSkills();

        var skills = await _repository.GetPlayerSkillsAsync(_player.Player.Id);

        foreach (var skill in skills)
        {
            _skills[skill.SkillId] = skill ?? throw new InvalidOperationException();
        }
    }

    public void Save()
    {
        foreach (var skill in _skills.Values)
        {
            _player.SaveSkill(skill);
        }
    }

    public ISkill? this[ESkill skillId] => _skills.TryGetValue(skillId, out var skill) ? skill : null;

    public void SetSkillGroup(ESkillGroup skillGroup)
    {
        if (!skillGroup.IsDefined() && skillGroup != 0) return;
        if (_player.GetPoint(EPoint.LEVEL) < MINIMUM_LEVEL) return;
        if (skillGroup != 0 && !HasPath(skillGroup)) return;

        // todo: prevent changing skill group in certain situations
        if (_player.SkillResetInFlight) return; // a refused write would put back a skill of the path left behind

        if (_player.Player.SkillGroup != skillGroup) ForgetWardAndBoost(); // the boost was of the path left behind

        _player.Player.SkillGroup = skillGroup;

        AssignDefaultActiveSkills();

        _player.Connection.Send(new ChangeSkillGroup { SkillGroup = skillGroup });
        if ((byte)skillGroup != 0) _player.RaiseQuestEvent(new(QuestEventKind.SkillGroup, (uint)skillGroup, 0));
    }

    public void ClearSkills()
    {
        // every point the levels gave (one a level, from the first): the spent ones come back with the ones still free
        _player.SetPoint(EPoint.SKILL, Math.Max(_player.GetPoint(EPoint.LEVEL), 1) - 1);

        ResetSkills();
    }

    public void ClearSubSkills()
    {
        ResetSubSkills(); // the points are what the level gives less what the skills hold: they all come back with the levels
        _player.SendPoints();
    }

    /// <summary>
    /// The support skill points left: one for each level from 10 on, less the levels the support skills that take points hold. Worked out from the level and the
    /// skills, so it is the same whether the levels came one at a time or together, and nothing is stored that could fall behind
    /// </summary>
    internal uint SupportPointsLeft()
    {
        var spent = 0;
        foreach (var (id, skill) in _skills)
        {
            // the Combo takes no points (SkillUp), so the levels its books give cost none
            if (id == ESkill.COMBO || skill.Level == ESkillLevel.UNLEARNED || _skillManager.GetSkill(id) is not { Type: ESkillCategoryType.PASSIVE_SKILLS } proto ||
                (proto.Flags & ESkillFlags.DISABLE_BY_POINT_UP) != 0) continue;
            // points raise a skill only up to M1, books do the rest; a level given by a book below M1 counts as spent
            spent += Math.Min((int)skill.Level, Math.Min((int)ESkillLevel.MASTER_M1, (int)proto.MaxLevel));
        }

        return (uint)Math.Max(0, (int)_player.Player.Level - (MINIMUM_LEVEL_SUB_SKILLS - 1) - spent);
    }

    private void ResetSkills()
    {
        ForgetWardAndBoost(); // their rows stay, unlearned, so that the save writes that over what was

        // store subskills in a temporary variable, clear the dictionary and then restore the subskills
        var subSkills = _skills
            .Where(sk => PassiveSkillIds.Contains(sk.Key) || WardAndBoost.IsOurs(sk.Key))
            .ToDictionary(sk => sk.Key, sk => sk.Value);

        _skills.Clear();

        AssignDefaultActiveSkills();

        foreach (var subSkill in subSkills)
        {
            _skills[subSkill.Key] = subSkill.Value;
        }

        SendSkillLevelsPacket();
    }

    private void ResetSubSkills()
    {
        // the riding skills are kept: their points are not the level's, so a reset could not give them back
        var riding = _skills.Where(s => IsRidingSkill(s.Key)).ToArray();

        // Assign default values to passive skills
        AssignDefaultPassiveSkills();
        foreach (var (id, skill) in riding) _skills[id] = skill;

        SendSkillLevelsPacket();
    }

    public void Reset(ESkill skillId)
    {
        if (!skillId.IsDefined())
        {
            return;
        }

        if (!_skills.TryGetValue(skillId, out var skill)) return;

        var effectiveLevelForRestore = skill.Level < MINIMUM_SKILL_LEVEL_UPGRADE
            ? skill.Level
            : MINIMUM_SKILL_LEVEL_UPGRADE;

        _player.AddPoint(EPoint.SKILL, (byte)effectiveLevelForRestore);

        skill.Level = ESkillLevel.UNLEARNED;
        skill.MasterType = ESkillMasterType.NORMAL;
        skill.NextReadTime = 0;
        skill.ReadsRequired = 0; // counted anew when it is a Master again

        SendSkillLevelsPacket();
    }

    public void SetLevel(ESkill skillId, ESkillLevel level)
    {
        if (!skillId.IsDefined())
        {
            return;
        }

        if (!_skills.TryGetValue(skillId, out var skill)) return;

        skill.Level = Min(SKILL_MAX_LEVEL, level);

        skill.MasterType = level switch
        {
            >= SKILL_MAX_LEVEL => ESkillMasterType.PERFECT_MASTER,
            >= ESkillLevel.GRAND_MASTER_G1 => ESkillMasterType.GRAND_MASTER,
            >= ESkillLevel.MASTER_M1 => ESkillMasterType.MASTER,
            _ => ESkillMasterType.NORMAL
        };

        // Reset reads required when new master type is learned
        switch (skill)
        {
            case { Level: ESkillLevel.MASTER_M1, ReadsRequired: 0, MasterType: ESkillMasterType.MASTER }:
            case { Level: ESkillLevel.GRAND_MASTER_G1, ReadsRequired: 0, MasterType: ESkillMasterType.GRAND_MASTER }:
                skill.ReadsRequired = ReadsToLevelUp(skill.Level);
                break;
        }
    }

    /// <summary>
    /// Successful book reads to leave <paramref name="level"/>: level - 19 from M1 up (M1 1, M10 10, G1 11...), as the
    /// original's count of reads >= level - 20; below M1 every read that succeeds levels up (0).
    /// </summary>
    private static uint ReadsToLevelUp(ESkillLevel level) =>
        level >= ESkillLevel.MASTER_M1 ? (uint)(level - ESkillLevel.MASTER_M1) + 1 : 0;

    public void SkillUp(ESkill skillId, ESkillLevelMethod method = ESkillLevelMethod.POINT)
    {
        if (!skillId.IsDefined())
        {
            _logger.LogWarning("Invalid skill id: {SkillId}", skillId);
            return;
        }

        var proto = ProtoOf(skillId);
        if (proto is null)
        {
            _logger.LogWarning("Skill not found: {SkillId}", skillId);
            return;
        }

        if (!proto.Id.IsDefined())
        {
            _logger.LogWarning("Invalid skill id: {SkillId}", skillId);
            return;
        }

        var skill = _skills.TryGetValue(proto.Id, out var playerSkill) ? playerSkill : null;
        if (skill is null)
        {
            _logger.LogWarning("Skill not found: {SkillId}", skillId);
            return;
        }

        if (RefuseOwnLanguage(skillId)) return; // no skill point goes into it either

        var wardOrBoost = WardAndBoost.IsOurs(skillId); // only a manual gives the first level
        if (!IsLearnableSkill(skillId) || wardOrBoost && skill.Level == ESkillLevel.UNLEARNED)
        {
            _player.SendText(Texts.Skills.CannotLearn);
            return;
        }

        if (proto.Type != 0)
        {
            switch (skill.MasterType)
            {
                case ESkillMasterType.GRAND_MASTER:
                    if (method != ESkillLevelMethod.QUEST) return;
                    break;
                case ESkillMasterType.PERFECT_MASTER:
                    return;
            }
        }

        switch (method)
        {
            case ESkillLevelMethod.POINT when skillId == ESkill.COMBO: // learnt from its books, which ask for the level
            case ESkillLevelMethod.POINT when skill.MasterType != ESkillMasterType.NORMAL:
            case ESkillLevelMethod.POINT
                when (proto.Flags & ESkillFlags.DISABLE_BY_POINT_UP) == ESkillFlags.DISABLE_BY_POINT_UP:
            case ESkillLevelMethod.BOOK when proto.Type != 0 && skill.MasterType != ESkillMasterType.MASTER &&
                                             !(wardOrBoost && skill.MasterType == ESkillMasterType.NORMAL):
                return;
        }

        if (_player.GetPoint(EPoint.LEVEL) < proto.LevelLimit) return;

        if (proto.PrerequisiteSkillVnum > 0)
        {
            var prerequisiteSkillLevel = (ESkillLevel)proto.PrerequisiteSkillLevel;
            if (skill.MasterType == ESkillMasterType.NORMAL && GetSkillLevel(proto.Id) < prerequisiteSkillLevel)
            {
                _player.SendText(Texts.Skills.PreviousFirst);
                return;
            }
        }

        if (method == ESkillLevelMethod.POINT && _player.SkillResetInFlight) return;
        // the point, the skill (and a promise or a count) are written together with the player's row
        if (method == ESkillLevelMethod.POINT && _player.RefusePointsWhileHeld()) return;

        if (method == ESkillLevelMethod.POINT)
        {
            EPoint idx; // enum

            switch (proto.Type)
            {
                case ESkillCategoryType.PASSIVE_SKILLS:
                    idx = EPoint.SUB_SKILL;
                    break;
                case ESkillCategoryType.WARRIOR_SKILLS: // warrior
                case ESkillCategoryType.NINJA_SKILLS: // ninja
                case ESkillCategoryType.SURA_SKILLS: // sura
                case ESkillCategoryType.SHAMAN_SKILLS: // shaman
                case ESkillCategoryType.LYCAN_SKILLS:
                    idx = EPoint.SKILL;
                    break;
                case ESkillCategoryType.HORSE_SKILLS:
                    if (!IsRidingSkill(skillId)) return; // a riding point goes only into the four riding skills
                    idx = EPoint.HORSE_SKILL;
                    break;
                default:
                    _logger.LogWarning("Invalid skill type: {SkillType}", proto.Type);
                    return;
            }

            if (_player.GetPoint(idx) < 1) return;

            _player.AddPoint(idx, -1);
        }

        SetLevel(proto.Id, GetSkillLevel(proto.Id) + 1);

        if (proto.Type != ESkillCategoryType.PASSIVE_SKILLS)
        {
            switch (skill.MasterType)
            {
                case ESkillMasterType.NORMAL:
                    if (GetSkillLevel(proto.Id) >= MINIMUM_SKILL_LEVEL_UPGRADE)
                    {
                        // after a Skill Reset Document the first class skill raised to 17 with a point is a Master for certain
                        if (method == ESkillLevelMethod.POINT && GetSkillLevel(proto.Id) == MINIMUM_SKILL_LEVEL_UPGRADE &&
                            proto.Type is ESkillCategoryType.WARRIOR_SKILLS or ESkillCategoryType.NINJA_SKILLS or ESkillCategoryType.SURA_SKILLS
                                or ESkillCategoryType.SHAMAN_SKILLS or ESkillCategoryType.LYCAN_SKILLS && !wardOrBoost && _player.HasMasterPromise)
                        {
                            SetLevel(proto.Id, ESkillLevel.MASTER_M1);
                            _player.KeepPromised((Skill)skill);
                            break;
                        }

                        var effectiveLevel = Min(ESkillLevel.MASTER_M1, GetSkillLevel(proto.Id));
                        var levelsUnder = ESkillLevel.MASTER_M2 - effectiveLevel;
                        var random = _player.Random.Next(1, levelsUnder + 1);
                        if (random == 1)
                        {
                            SetLevel(proto.Id, ESkillLevel.MASTER_M1);
                        }
                    }

                    break;
                case ESkillMasterType.MASTER:
                    if (GetSkillLevel(proto.Id) >= ESkillLevel.GRAND_MASTER_G1)
                    {
                        var effectiveLevel = Min(ESkillLevel.GRAND_MASTER_G1, GetSkillLevel(proto.Id));
                        var levelsUnder = ESkillLevel.GRAND_MASTER_G2 - effectiveLevel;
                        var random = _player.Random.Next(1, levelsUnder + 1);
                        if (random == 1)
                        {
                            SetLevel(proto.Id, ESkillLevel.GRAND_MASTER_G1);
                        }
                    }

                    break;
                case ESkillMasterType.GRAND_MASTER:
                    if (GetSkillLevel(proto.Id) >= ESkillLevel.PERFECT_MASTER_P)
                    {
                        SetLevel(proto.Id, ESkillLevel.PERFECT_MASTER_P);
                    }

                    break;
            }
        }

        _logger.LogInformation("Skill up: {SkillId} ({Name}) [{Master}] -> {Level} ({LevelName})", proto.Id, proto.Name,
            skill.MasterType, (byte)GetSkillLevel(proto.Id), GetSkillLevel(proto.Id).GetName());

        if (proto.Type == ESkillCategoryType.PASSIVE_SKILLS)
        {
            ApplyPassiveAffects();
        }

        if (wardOrBoost && method == ESkillLevelMethod.POINT) CountPoint((Skill)skill);

        _player.SendPoints();
        SendSkillLevelsPacket();
        _player.RaiseQuestEvent(new(QuestEventKind.SkillUp, (uint)proto.Id, (uint)GetSkillLevel(proto.Id)));
    }

    /// <summary>Horseback Slash, Horse Stump, Power Wave and the ninja's Arrow Storm (137 to 140)</summary>
    internal static bool IsRidingSkill(ESkill skill) =>
        skill is ESkill.HORSE_WILD_ATTACK or ESkill.HORSE_CHARGE or ESkill.HORSE_ESCAPE or ESkill.HORSE_WILD_ATTACK_RANGE;

    /// <summary>Every riding skill the class can learn is at M1 or above: a manual has nothing to give</summary>
    internal bool RidingSkillsAreFull() =>
        new[] { ESkill.HORSE_WILD_ATTACK, ESkill.HORSE_CHARGE, ESkill.HORSE_ESCAPE, ESkill.HORSE_WILD_ATTACK_RANGE }
            .Where(s => s != ESkill.HORSE_WILD_ATTACK_RANGE || _player.Player.PlayerClass.GetClass() == EPlayerClass.NINJA)
            .All(s => GetSkillLevel(s) >= ESkillLevel.MASTER_M1);

    private bool RefuseOwnLanguage(ESkill skillId)
    {
        if (skillId != KingdomLanguage.SkillOf(_player.Empire)) return false;

        _player.SendText(Texts.Skills.OwnLanguage);
        return true;
    }

    private bool IsLearnableSkill(ESkill skillId)
    {
        var proto = ProtoOf(skillId);
        if (proto is null)
        {
            return false;
        }

        if (GetSkillLevel(skillId) >= SKILL_MAX_LEVEL) return false;

        // Like the original, nothing goes up before a skill group is chosen, passives and horse
        // skills included. Checked here so a skill book is refused before it costs the book and the experience.
        if (!HasSkillGroup) return false;

        if (proto.Type == ESkillCategoryType.PASSIVE_SKILLS)
        {
            return GetSkillLevel(skillId) < (ESkillLevel)proto.MaxLevel;
        }

        if (proto.Type == ESkillCategoryType.HORSE_SKILLS)
        {
            return skillId != ESkill.HORSE_WILD_ATTACK_RANGE ||
                   _player.Player.PlayerClass.GetClass() == EPlayerClass.NINJA;
        }

        return proto.Type == ESkillCategoryType.LYCAN_SKILLS
            ? _player.Player.PlayerClass.GetClass() == EPlayerClass.LYCAN
            : (int)proto.Type - 1 == JobIndex;
    }

    internal ESkillLevel GetSkillLevel(ESkill skillId)
    {
        if (!skillId.IsDefined() || !_skills.TryGetValue(skillId, out var skill))
        {
            return ESkillLevel.UNLEARNED;
        }

        return Min(SKILL_MAX_LEVEL, skill.Level);
    }

    public bool CanUse(ESkill skillId)
    {
        if (skillId == 0) return false;

        var skillGroup = _player.Player.SkillGroup;

        if (HasSkillGroup)
        {
            for (var i = 0; i < SKILL_COUNT; i++)
            {
                if (SkillList[JobIndex, (byte)skillGroup - 1, i] == skillId)
                {
                    return true;
                }
            }
        }

        switch (skillId)
        {
            case ESkill.HORSE_WILD_ATTACK:
            case ESkill.HORSE_CHARGE:
            case ESkill.HORSE_ESCAPE:
                return true; // whether they work is the horse's: see PlayerEntity.CannotUse
            case ESkill.HORSE_WILD_ATTACK_RANGE:
                return _player.Player.PlayerClass.GetClass() == EPlayerClass.NINJA;

            case ESkill.LEADERSHIP:
            case ESkill.COMBO:
            case ESkill.MINING:
            case ESkill.LANGUAGE_SHINSOO:
            case ESkill.LANGUAGE_CHUNJO:
            case ESkill.LANGUAGE_JINNO:
            case ESkill.POLYMORPH:
            case ESkill.HORSE_RIDING:
            case ESkill.HORSE_SUMMON:
            case ESkill.GUILD_EYE:
            case ESkill.GUILD_BLOOD:
            case ESkill.GUILD_BLESS:
            case ESkill.GUILD_SEONGHWI:
            case ESkill.GUILD_ACCELERATION:
            case ESkill.GUILD_BUNNO:
            case ESkill.GUILD_JUMUN:
            case ESkill.GUILD_TELEPORT:
            case ESkill.GUILD_DOOR:
                return true;
        }

        return false;
    }

    public void Send()
    {
        SendSkillLevelsPacket();
        ApplyPassiveAffects();
    }

    public void ApplyPassiveAffects()
    {
        _player.ClearPassiveAffects();

        foreach (var skillId in PassiveSkillIds)
        {
            if (!_skills.TryGetValue(skillId, out var skill)) continue;
            if (skill.Level == ESkillLevel.UNLEARNED) continue;

            var proto = _skillManager.GetSkill(skillId);
            if (proto is null) continue;

            var level = (int)skill.Level;
            ApplyPassiveAffect(proto.AffectFlag, proto.PointOnType, proto.PointPoly, level);
            ApplyPassiveAffect(proto.AffectFlag2, proto.PointOnType2, proto.PointPoly2, level);
        }
    }

    private void ApplyPassiveAffect(EAffectFlags affectFlag, EApplyType applyOn, string poly, int level)
    {
        if (applyOn == EApplyType.NONE) return;
        // Passive skills use the raw skill level as k
        var value = Evaluate(poly, BuildVariables(level));
        if (value == 0) return;

        _player.AddAffect((uint)affectFlag, applyOn, value, 0, -1, 0, isPassive: true);
    }

    /// <summary>Using the Combo switches its longer chain on or off, with no cost and no wait</summary>
    private bool SwitchCombo()
    {
        if ((int)GetSkillLevel(ESkill.COMBO) == 0 || _player.CannotUse(ESkill.COMBO)) return false;
        return _player.TrySwitchCombo();
    }

    public bool UseActiveSkill(ESkill skillId, IEntity? target = null)
    {
        if (skillId == ESkill.COMBO) return SwitchCombo();

        var proto = _skillManager.GetSkill(skillId);
        if (proto is null || proto.Type == ESkillCategoryType.PASSIVE_SKILLS) return false;
        if (!CanUse(skillId) || !_skills.TryGetValue(skillId, out var skill)) return false;
        var level = (int)GetSkillLevel(skillId);
        if (_player.CannotUse(skillId)) // dead, stunned or polymorphed (S1-25); in the saddle only the riding skills, and only on a military horse
        {
            if (IsRidingSkill(skillId) && level > 0 && !_player.Dead && !_player.OnMilitaryHorse) _player.SendText(Texts.Horse.RidingNeedsHorse);
            return false;
        }

        if (level == 0) return false;
        if (LycanSkills.Ids.Contains(skillId) && !(_player.WornWeapon() is { } worn && worn.IsType(EItemType.WEAPON) && worn.Subtype == (byte)EWeaponType.CLAW))
        {
            _player.SendText(Texts.Skills.NeedClaws);
            return false;
        }

        // no strength of their own is given: a riding skill whose table row has no numbers is learnt but not used
        if (IsRidingSkill(skillId) && (string.IsNullOrWhiteSpace(proto.CooldownPoly) || string.IsNullOrWhiteSpace(proto.SpCostPoly) || string.IsNullOrWhiteSpace(proto.PointPoly)))
        {
            _player.SendText(Texts.Horse.RidingNotSet);
            return false;
        }

        // Using a toggle skill that is on switches it off, with no cost and no cooldown
        if ((proto.Flags & ESkillFlags.TOGGLE) != 0 && _player.RemoveAffects((uint)skillId)) return true;

        // a charge skill (the warrior's dash, the horse charge): the first use only makes its user fast; used again, or
        // on a victim, it hits and the speed goes. The hit is not bound by the wait, which the first use started.
        var dashing = IsChargeSkill(skillId) && _player.HasAffect((uint)skillId);
        if (IsChargeSkill(skillId) && (dashing || target is not null && target != _player))
        {
            if (target is not Entity victim || victim == _player) return false;
            if (!dashing && !UseActiveSkill(skillId, _player)) return false;
            if (_player.CanHurt(victim) && _player.AcceptSkillTarget(proto, victim))
            {
                OpenCast(skillId, proto, level, skill.MasterType >= ESkillMasterType.GRAND_MASTER, 0, victim.Vid);
                HitAround(_casts[skillId], victim, victim);
            }

            _player.RemoveAffects((uint)skillId);
            return true;
        }

        if (_cooldownExpiry.TryGetValue(skillId, out var expiry) && _player.ClockMs < expiry && !_player.NoSkillWaits)
        {
            // used again before the cooldown ended: the hits of the last use stop too
            if (_casts.TryGetValue(skillId, out var running)) running.Stop();
            return false;
        }

        // S2-04, as the original: a target too far refuses the skill, here before it is paid for
        if (target is not null && target != _player && (proto.Flags & ESkillFlags.SELF_ONLY) == 0 &&
            !_player.AcceptSkillTarget(proto, target))
            return false;

        // A buff or a heal that is not for its user alone goes to the player it was aimed at when that one may get it
        // (see PlayerEntity.CanSupport; anyone else is refused, the client can ask for any target); aimed at nothing,
        // a monster or oneself it is for its user
        var recipient = _player;
        if ((proto.Flags & (ESkillFlags.SELF_ONLY | DamageFlags)) == 0 && target is PlayerEntity ally && ally != _player)
        {
            if (!_player.CanSupport(ally, proto)) return false;
            recipient = ally;
        }

        var vars = BuildVariables(SkillFormula.ClassSkillK(level, proto.MaxLevel));
        // The client always asks for the grand master version; it only changes something from G1 up
        var grandMaster = skill.MasterType >= ESkillMasterType.GRAND_MASTER;

        // Everything is worked out before paying: a formula that does not evaluate, or a buff that gives
        // nothing, fails the cast without spending SP or starting the cooldown
        int value = 0, duration = 0, drain = 0, value2 = 0, duration2 = 0;
        if (proto.PointOnType != EApplyType.NONE &&
            (!TryEvaluate(grandMaster && !string.IsNullOrEmpty(proto.MasterBonusPoly)
                     ? proto.MasterBonusPoly
                     : proto.PointPoly, vars, out value)
             || !TryEvaluate(proto.DurationPoly, vars, out duration)
             || !TryEvaluate(proto.DurationSpCostPoly, vars, out drain)))
            return false;

        if (proto.PointOnType2 != EApplyType.NONE &&
            (!TryEvaluate(proto.PointPoly2, vars, out value2)
             || !TryEvaluate(string.IsNullOrEmpty(proto.DurationPoly2) ? proto.DurationPoly : proto.DurationPoly2,
                 vars, out duration2)))
            return false;

        // the blocker's seconds on what the skill puts on: the good effects only (never a stun, a slow, poison or fire: see PlayerSkills.Attack), and only on a skill that lasts
        var extra = _player.RoleSkillSeconds;
        if (extra > 0)
        {
            if (duration > 0) duration += extra;
            if (duration2 > 0) duration2 += extra;
        }

        // a heal: the point it works on is HP or SP, not an apply, and nothing lasts
        var healsHp = (proto.Flags & DamageFlags) == 0 && proto.PointOn.Equals("HP", StringComparison.OrdinalIgnoreCase);
        var healsSp = (proto.Flags & DamageFlags) == 0 && proto.PointOn.Equals("SP", StringComparison.OrdinalIgnoreCase);
        var heal = 0;
        if ((healsHp || healsSp) && !TryEvaluate(grandMaster && !string.IsNullOrEmpty(proto.MasterBonusPoly)
                ? proto.MasterBonusPoly
                : proto.PointPoly, vars, out heal))
        {
            return false;
        }

        // the Muyeong has no apply: its affect only says it is on, for as long as it lasts and at its cost per second
        int muyeongTime = 0, muyeongDrain = 0;
        if (skillId == ESkill.FLAME_SPIRIT && (!TryEvaluate(proto.DurationPoly, vars, out muyeongTime) ||
                                              !TryEvaluate(proto.DurationSpCostPoly, vars, out muyeongDrain)))
        {
            return false;
        }

        if (extra > 0)
        {
            if (muyeongTime > 0) muyeongTime += extra;
        }

        // somebody else's buff does not take the place of one that is as good: that one is skipped, and if nothing
        // would be better the cast is refused before it is paid
        ArgumentNullException.ThrowIfNull(recipient);
        var put1 = proto.PointOnType != EApplyType.NONE &&
                   (recipient == _player || !recipient.HasAtLeast((uint)skillId, proto.PointOnType, value, duration));
        var put2 = proto.PointOnType2 != EApplyType.NONE &&
                   (recipient == _player || !recipient.HasAtLeast((uint)skillId, proto.PointOnType2, value2, duration2));
        var givesAffect = proto.PointOnType != EApplyType.NONE || proto.PointOnType2 != EApplyType.NONE;

        // a buff with a flag and no point (the stealth): its affect only says it is on, for its time and at its cost per second
        var flagOnly = !givesAffect && proto.AffectFlag != EAffectFlags.NONE && skillId != ESkill.FLAME_SPIRIT &&
                       (proto.Flags & (DamageFlags | ESkillFlags.REMOVE_BAD_AFFECT)) == 0 && heal == 0 && !healsHp && !healsSp;
        int flagTime = 0, flagDrain = 0;
        if (flagOnly && (!TryEvaluate(proto.DurationPoly, vars, out flagTime) ||
                         !TryEvaluate(proto.DurationSpCostPoly, vars, out flagDrain)))
            return false;
        if (extra > 0 && flagTime > 0) flagTime += extra;
        // as for the point buffs: another player's stealth is not replaced by one that is shorter, and the cast is refused before it is paid
        if (flagOnly && recipient != _player && recipient.HasAtLeast((uint)skillId, EApplyType.NONE, 0, flagTime)) return false;
        if (givesAffect && !put1 && !put2 && heal == 0) return false;

        var isBuff = (proto.Flags & ESkillFlags.ATTACK) == 0 &&
                     (proto.PointOnType != EApplyType.NONE || proto.PointOnType2 != EApplyType.NONE);
        if (isBuff && value == 0 && value2 == 0) return false;

        if (!TryEvaluate(proto.CooldownPoly, vars, out var cooldown)) return false;

        // The server checks and takes the cost; the client may ask for a skill the player cannot pay for
        var payWithHp = (proto.Flags & ESkillFlags.USE_HP_AS_COST) != 0;
        var costVars = vars with { MaxV = vars.MaxSp, V = payWithHp ? _player.Health : _player.Mana };
        if (!TryEvaluate(grandMaster && !string.IsNullOrEmpty(proto.GrandMasterAddSpCostPoly)
                ? proto.GrandMasterAddSpCostPoly
                : proto.SpCostPoly, costVars, out var cost)) return false;
        cost = Math.Max(0, cost);

        if (payWithHp)
        {
            // stricter than the original (HP < cost): paying with the last HP would leave the player alive at 0
            if (_player.Health <= cost) return false;
            _player.Health -= cost;
        }
        else
        {
            if (_player.Mana < cost) return false;
            _player.Mana -= cost;
        }

        _player.EndReviveProtection(); // a skill he used, paid for: the monsters may take him again
        if ((proto.Flags & DamageFlags) != 0) _player.EndStealth(); // an offensive one shows him; a buff does not

        // S2-68: what helps a member of the party takes part in its fight: a heal that had life to give, a blessing for its time, a cleansing
        // that had something to take off. On oneself, or on somebody outside the party, it counts for nothing
        var helpsAMember = recipient != _player && _player.Party is { } party && recipient.Party?.Id == party.Id;
        var hadRoomToHeal = helpsAMember && (healsHp ? recipient.Health < recipient.GetPoint(EPoint.MAX_HP) : recipient.Mana < recipient.GetPoint(EPoint.MAX_SP));
        var hadBadStatus = helpsAMember && recipient.HasBadStatus;

        // the SP the affect takes each second is the user's: only on itself
        ArgumentNullException.ThrowIfNull(recipient);
        if (put1)
            recipient.AddAffect((uint)skillId, proto.PointOnType, value, (uint)proto.AffectFlag, duration,
                recipient == _player ? drain : 0);
        if (put2)
            recipient.AddAffect((uint)skillId, proto.PointOnType2, value2, (uint)proto.AffectFlag2, duration2, 0);
        if (flagOnly)
            recipient.AddAffect((uint)skillId, EApplyType.NONE, 0, (uint)proto.AffectFlag, flagTime,
                recipient == _player ? flagDrain : 0, evenIfZero: true);
        if (skillId == ESkill.FLAME_SPIRIT)
        {
            _player.AddAffect((uint)skillId, EApplyType.NONE, 0, (uint)EAffectFlags.MUYEONG, muyeongTime, muyeongDrain,
                evenIfZero: true);
            StartMuyeong(proto, level, grandMaster);
        }

        if (heal > 0)
        {
            var before = healsHp ? recipient.Health : recipient.Mana;
            GiveBack(recipient, healsHp, heal);
            if (hadRoomToHeal)
            {
                _player.TookPart();
                _player.Acted();
                _player.Worked((healsHp ? recipient.Health : recipient.Mana) - before);
            }
        }

        if (skillId == ESkill.INDIGO_WOLF_SOUL) BlessParty(proto, value, value2, duration, duration2);

        if (helpsAMember && (put1 || put2))
        {
            _player.TookPartByBlessing(Math.Max(put1 ? duration : 0, put2 ? duration2 : 0));
            _player.Acted();
            _player.Cast();
        }
        if ((proto.Flags & ESkillFlags.REMOVE_BAD_AFFECT) != 0 && SkillProgram.For(proto).Point2 is { } chance &&
            chance.TryEvaluate(vars, _player.Random, out var percent) && _player.Random.Next(1, 101) <= percent)
        {
            recipient.RemoveBadStatus();
            if (hadBadStatus)
            {
                _player.TookPart();
                _player.Acted();
                _player.Cast();
            }
        }

        var cooldownMs = 0;
        if (cooldown > 0)
        {
            var castSpeed = 100 + _player.GetBonus(EApplyType.CAST_SPEED);
            cooldownMs = CooldownForCastSpeed(cooldown * 1000, castSpeed);
            _cooldownExpiry[skillId] = _player.ClockMs + cooldownMs;
        }

        if (cost > 0) _player.SendPoints();
        if (cooldownMs / 1000 > _skillsOptions.CooldownSaveSeconds) _player.SaveAffects(); // the wait goes on after a relog

        // the client jumps to its victim: towards it and up to the skill's reach (too far a victim was refused above)
        if (skillId == ESkill.WOLF_POUNCE && target is Entity prey && prey != _player && _player.CanHurt(prey)) _player.AllowLeap(prey, proto.TargetRange);

        // an attack skill: its hits follow (attack packets or shots), or come now if it hits around its user
        if (skillId == ESkill.FLAME_SPIRIT) return true; // it strikes on its own
        // a skill that ends behind its victim: the server puts the player there, once for each use (the ambush is judged from where he stood before)
        var from = (_player.PositionX, _player.PositionY);
        if (target is Entity foe && foe != _player && _skillsOptions.Leaps.TryGetValue((byte)skillId, out var behind) && _player.CanHurt(foe))
            _player.LeapBehind(foe, behind);
        OpenCast(skillId, proto, level, grandMaster, cooldownMs, target?.Vid ?? 0, from);
        return true;
    }

    /// <summary>The indigo soul reaches the members of his party too, those he could give it to (same kingdom, in reach, not dueling)</summary>
    private void BlessParty(SkillData proto, int value, int value2, int duration, int duration2)
    {
        if (_player.Party is not { } party) return;
        var helped = false;
        foreach (var other in _player.NearbyEntities)
        {
            if (other is not PlayerEntity member || member == _player || member.Party?.Id != party.Id || !_player.CanSupport(member, proto)) continue;
            // as with any buff for another: one that is as good is not replaced
            if (!member.HasAtLeast((uint)proto.Id, proto.PointOnType, value, duration))
            {
                member.AddAffect((uint)proto.Id, proto.PointOnType, value, 0, duration, 0);
                helped = true;
            }

            if (!member.HasAtLeast((uint)proto.Id, proto.PointOnType2, value2, duration2))
            {
                member.AddAffect((uint)proto.Id, proto.PointOnType2, value2, 0, duration2, 0);
                helped = true;
            }
        }

        if (!helped) return;
        _player.TookPartByBlessing(Math.Max(duration, duration2));
        _player.Acted();
        _player.Cast();
    }

    /// <summary>The skills that first make their user fast and hit when used again (the original's charge skills)</summary>
    internal static bool IsChargeSkill(ESkill skill) => skill is ESkill.DASH or ESkill.HORSE_CHARGE;

    private static void GiveBack(PlayerEntity recipient, bool hp, int amount)
    {
        var before = hp ? recipient.Health : recipient.Mana;
        if (hp) recipient.Health = Math.Min(recipient.GetPoint(EPoint.MAX_HP), recipient.Health + amount);
        else recipient.Mana = Math.Min(recipient.GetPoint(EPoint.MAX_SP), recipient.Mana + amount);
        recipient.SendPointChange(hp ? EPoint.HP : EPoint.SP, (hp ? recipient.Health : recipient.Mana) - before);
    }

    /// <summary>
    /// The affects a dispel takes off, the ones that help the one who has them: the speed and stat potions (move and
    /// attack speed 200 and 201, strength, dexterity, constitution and intelligence 204 to 207) and the buffs of the
    /// skills. Not confirmed here: the original also lists one affect of a seasonal event item, which is left out.
    /// </summary>
    internal static bool IsGoodAffect(uint type) => type is 200 or 201 or >= 204 and <= 207 or PlayerEntity.QuestBoostAffect ||
        type <= byte.MaxValue && (ESkill)(byte)type is ESkill.BERSERKER_FURY
        or ESkill.AURA_OF_THE_SWORD or ESkill.STRONG_BODY or ESkill.STEALTH or ESkill.FEATHER_WALK
        or ESkill.ENCHANTED_BLADE or ESkill.FEAR or ESkill.ENCHANTED_ARMOR or ESkill.DARK_PROTECTION or ESkill.BLESSING
        or ESkill.REFLECT or ESkill.DRAGON_AID or ESkill.SWIFTNESS or ESkill.ATTACK_UP
        or ESkill.CRIMSON_WOLF_SOUL or ESkill.INDIGO_WOLF_SOUL;

    /// <summary>
    /// Cooldown after cast speed (100 = normal): above 100 it shrinks in proportion (200 halves it),
    /// below 100 every missing point adds 1 %. The percentage is a whole number first, as in the original
    /// (speed 130 gives 76 %).
    /// </summary>
    internal static int CooldownForCastSpeed(int milliseconds, int castSpeed)
    {
        var percent = castSpeed >= 100 ? 10000 / castSpeed : 200 - castSpeed;
        return (int)((long)milliseconds * percent / 100);
    }

    /// <summary>
    /// The worn weapon's magic value for the formulas, as the damage of a skill works it out: a roll between its two magic values plus its
    /// refine bonus, one roll for each set of variables (a use of a skill builds them once). 0 with no weapon: no roll is taken then.
    /// Heals and buffs use it too (the cure's amount grows with the weapon)
    /// </summary>
    private double MagicWeaponValue() =>
        _player.WornWeapon() is { } weapon && weapon.IsType(EItemType.WEAPON)
            ? Between(_player.Random, weapon.Values[1], weapon.Values[2]) + weapon.Values[5]
            : 0;

    private SkillFormulaVariables BuildVariables(double k) => new()
    {
        K = k,
        Lv = _player.GetPoint(EPoint.LEVEL),
        Iq = _player.GetPoint(EPoint.IQ),
        Str = _player.GetPoint(EPoint.ST),
        Dex = _player.GetPoint(EPoint.DX),
        Con = _player.GetPoint(EPoint.HT),
        // ponytail: the original uses the computed melee/magic damage against self here; attack grade is
        // close enough for buffs, switch to the real damage formula when skill damage lands on the server
        Atk = _player.GetPoint(EPoint.ATTACK_GRADE),
        Mwep = MagicWeaponValue(),
        // ponytail: the original computes the attack rating against self; only damage formulas use it
        Ar = 1,
        Def = _player.GetPoint(EPoint.DEFENCE_GRADE),
        Odef = (double)_player.GetPoint(EPoint.DEFENCE_GRADE) - _player.GetPoint(EPoint.DEFENCE_BONUS),
        MaxHp = _player.GetPoint(EPoint.MAX_HP),
        MaxSp = _player.GetPoint(EPoint.MAX_SP),
        MaxV = _player.MovementSpeed, // the movement speed, limited as the original's
        Chain = 0,
        HorseLevel = 0 // no horse levels yet
    };

    /// <summary>Evaluates a skill formula truncated to an integer; an invalid formula gives 0.</summary>
    private int Evaluate(string formula, in SkillFormulaVariables vars) =>
        TryEvaluate(formula, vars, out var value) ? value : 0;

    /// <summary>Evaluates a skill formula truncated to an integer; logs and returns false if it is invalid.</summary>
    private bool TryEvaluate(string formula, in SkillFormulaVariables vars, out int value)
    {
        if (SkillFormula.TryEvaluate(formula, vars, out var result, _player.Random))
        {
            value = (int)result;
            return true;
        }

        value = 0;
        if (_logger.IsEnabled(LogLevel.Warning))
            _logger.LogWarning("Invalid skill formula '{Formula}' (k={K})", formula, vars.K);
        return false;
    }

    private const int ComboMaxLevel = 2, FirstComboLevel = 30, SecondComboLevel = 50;

    /// <summary>
    /// Who may read a book of the Leadership or of the Combo now, with the text that says why not. The Leadership's three books go by grade
    /// (<paramref name="volume"/> 0: below M1, 1: M1 to G1, 2: G1 to P); any Combo book gives level 1 from player level 30 and level 2 from 50.
    /// The read itself is that of every skill book.
    /// </summary>
    internal bool CanReadSupportBook(ESkill skillId, uint volume)
    {
        if (_player.IsPolymorphed)
        {
            _player.SendText(Texts.Polymorph.NotNow);
            return false;
        }

        var level = (int)GetSkillLevel(skillId);
        var needed = (int)(_skillManager.GetSkill(skillId)?.LevelLimit ?? 0);
        if (skillId == ESkill.COMBO)
        {
            if (level >= ComboMaxLevel)
            {
                _player.SendText(Texts.Skills.CannotLearn);
                return false;
            }

            needed = Math.Max(needed, level == 0 ? FirstComboLevel : SecondComboLevel);
        }
        else if (skillId is ESkill.LANGUAGE_SHINSOO or ESkill.LANGUAGE_CHUNJO or ESkill.LANGUAGE_JINNO) // one book for every level, up to M1
        {
            if (level >= KingdomLanguage.Full)
            {
                _player.SendText(Texts.Skills.CannotLearn);
                return false;
            }
        }
        else if (skillId == ESkill.MINING) // one guide for every level, from 0 to the last
        {
            if (level >= (int)SKILL_MAX_LEVEL)
            {
                _player.SendText(Texts.Skills.CannotLearn);
                return false;
            }
        }
        else if (level < (int)SKILL_MAX_LEVEL && volume != (level < (int)ESkillLevel.MASTER_M1 ? 0u : level < (int)ESkillLevel.GRAND_MASTER_G1 ? 1u : 2u))
        {
            _player.SendText(Texts.Skills.WrongBookGrade);
            return false;
        }

        if (_player.GetPoint(EPoint.LEVEL) < needed)
        {
            _player.SendText(Texts.Skills.BookNeedsLevel, needed);
            return false;
        }

        return true;
    }

    public bool LearnSkillByBook(ESkill skillId) =>
        CanLearnSkillByBook(skillId, out var skill) && ReadSkillBook(skillId, skill);

    /// <summary>
    /// The checks of <see cref="LearnSkillByBook"/>, with their messages, before anything changes: the original uses
    /// the book up only when they pass (the read itself may still fail).
    /// </summary>
    internal bool CanLearnSkillByBook(ESkill skillId, [NotNullWhen(true)] out Skill? skill)
    {
        skill = null;
        var proto = ProtoOf(skillId);
        if (proto is null)
        {
            return false;
        }

        if (RefuseOwnLanguage(skillId)) return false; // before the book is used up

        if (!IsLearnableSkill(skillId))
        {
            _player.SendText(Texts.Skills.CannotLearn);
            return false;
        }

        // at the last level there is no experience to ask for or to take: the book still has its wait, its chance and its reads
        if (!_player.AtLastLevel && _player.GetPoint(EPoint.EXPERIENCE) < _skillsOptions.SkillBookNeededExperience)
        {
            _player.SendText(Texts.Skills.NotEnoughExperience);
            return false;
        }

        skill = _skills.TryGetValue(skillId, out var playerSkill) ? playerSkill : null;
        if (skill is null)
        {
            _logger.LogWarning("Skill not found: {SkillId}", skillId);
            return false;
        }

        if (proto.Type != 0)
        {
            // a ward's and a boost's books teach from level 1, the others from master
            if (skill.MasterType != ESkillMasterType.MASTER && !(WardAndBoost.IsOurs(skillId) && skill.MasterType == ESkillMasterType.NORMAL))
            {
                _player.SendText(Texts.Skills.CannotLearn);
                return false;
            }
        }

        var currentTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // the original's no-book-delay affect skips the wait once; it is used up by the read (ReadSkillBook)
        if (currentTime < skill.NextReadTime && !_player.HasAffect(NoBookDelayAffect))
        {
            _player.SendText(Texts.Skills.BookTooSoon, skill.NextReadTime - currentTime);
            return false;
        }

        return true;
    }

    /// <summary>The book affects <see cref="ReadSkillBook"/> uses up at <paramref name="now"/> (unix seconds)</summary>
    internal uint[] AffectsUsedUpByRead(Skill skill, long now)
    {
        ArgumentNullException.ThrowIfNull(skill);
        var waiting = now < skill.NextReadTime;
        if (waiting && !_player.HasAffect(NoBookDelayAffect)) return []; // no read
        var bonus = _player.HasAffect(BookReadBonusAffect);
        return (waiting, bonus) switch
        {
            (true, true) => [NoBookDelayAffect, BookReadBonusAffect],
            (true, false) => [NoBookDelayAffect],
            (false, true) => [BookReadBonusAffect],
            _ => [],
        };
    }

    /// <summary>The read itself, once <see cref="CanLearnSkillByBook"/> passed: the experience, the roll and the level</summary>
    /// <param name="guide">the book is the Mining Guide: the experience is asked for and not taken, its own chances, one level a success</param>
    /// <param name="now">unix seconds; the time <see cref="AffectsUsedUpByRead"/> was given, so both agree</param>
    /// <param name="useUpAffects">false: the book affects it reads stay on, and the caller takes off
    /// <see cref="AffectsUsedUpByRead"/> once the book's use is committed (the read runs in its write unit)</param>
    internal bool ReadSkillBook(ESkill skillId, Skill skill, long? now = null, bool useUpAffects = true, int chance = 0, bool guide = false, bool oneLevel = false)
    {
        // the book is used up with the read: only then do the affects go, as in the original's book read.
        // Still waiting without the affect (gone since the check): no read, the wait stays the server's.
        if ((now ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()) < skill.NextReadTime)
        {
            if (!UseUp(NoBookDelayAffect)) return false;
            _player.SendText(Texts.Skills.ScrollSkipsWait);
        }

        if (!_player.AtLastLevel && !guide) // nothing is taken at the last level, and no packet of 0 goes out
        {
            var experienceBefore = _player.GetPoint(EPoint.EXPERIENCE);
            _player.AddPoint(EPoint.EXPERIENCE, -_skillsOptions.SkillBookNeededExperience);
            // its own packet: a kill no longer sends all the points, which used to show this too
            _player.SendPointChange(EPoint.EXPERIENCE, (long)_player.GetPoint(EPoint.EXPERIENCE) - experienceBefore);
        }

        var previousLevel = skill.Level;
        if (skill.ReadsRequired == 0) skill.ReadsRequired = ReadsToLevelUp(skill.Level); // saved before G+ counted

        // 35 %, as the original's number(1, 100) > 65 (LearnSkillByBook); with BookReadBonusAffect, used up
        // by this read, over 0: it always succeeds
        var bonus = UseUp(BookReadBonusAffect);
        var failBelow = guide ? bonus ? 25 : 50 : bonus ? 0 : chance > 0 ? 100 - chance : 65; // the guide: 50 %, 75 % with the scroll; chance: the book's own, when it has one
        var readSuccess = _player.Random.Next(1, 101) > failBelow;

        if (readSuccess)
        {
            // <= 1, not - 1 == 0: below M1 it is 0 (uint), and every read levels up, as in the original
            if (skill.ReadsRequired <= 1 || guide || oneLevel) // the guide and the training books: one level for each success
            {
                SkillUp(skillId, ESkillLevelMethod.BOOK);
                skill.ReadsRequired = ReadsToLevelUp(skill.Level);
            }
            else
            {
                skill.ReadsRequired = Math.Max(1, skill.ReadsRequired - 1);
            }
        }

        if (previousLevel != skill.Level)
        {
            _player.SendText(Texts.Skills.Learned);
        }
        else
        {
            if (readSuccess) _player.SendText(Texts.Skills.BookRead, skill.ReadsRequired);
            else _player.SendText(Texts.Skills.BookFailed);
        }

        return true;

        bool UseUp(uint affect) => useUpAffects ? _player.RemoveAffects(affect) : _player.HasAffect(affect);
    }

    // The original's grand master tables (not its Korean ones), by grade: G1 is 0, G10 is 9. Reads
    // count every soul stone read of the skill (never reset); each read succeeds one time in BookCount, never
    // below MinReads and always above MaxReads
    internal static readonly int[] GrandMasterBookCount = [3, 3, 5, 5, 7, 7, 10, 10, 10, 20];
    internal static readonly int[] GrandMasterMinReads = [1, 1, 1, 2, 2, 3, 3, 4, 5, 6];
    internal static readonly int[] GrandMasterMaxReads = [5, 7, 9, 11, 13, 15, 20, 25, 30, 35];

    /// <summary>
    /// The skills a soul stone can train (as the original quest lists them): this group's active
    /// skills from G1 to G10. None without a skill group.
    /// </summary>
    internal List<ESkill> GrandMasterSkills()
    {
        var skills = new List<ESkill>();
        if (!HasSkillGroup) return skills;
        for (var i = 0; i < SKILL_COUNT; i++)
        {
            var skillId = SkillList[JobIndex, (byte)_player.Player.SkillGroup - 1, i];
            if (GetSkillLevel(skillId) is >= ESkillLevel.GRAND_MASTER_G1 and < SKILL_MAX_LEVEL) skills.Add(skillId);
        }

        return skills;
    }

    /// <summary>
    /// A soul stone read (as the original), in the stone's write unit: one more read counted;
    /// BookReadBonusAffect, if on, halves the book count (rounded up), and the caller takes it off once the
    /// stone's use is committed (as ReadSkillBook with useUpAffects false); the roll
    /// is number(1, count) == 2, false below the grade's minimum reads and true above its maximum; a success is
    /// one grade (G10 goes to P). The skill's own wait is set as the original does (8 to 12 hours).
    /// </summary>
    /// <returns>The grade went up. False also for a skill that is not at grand master (nothing changes).</returns>
    internal bool ReadGrandMaster(ESkill skillId, long now)
    {
        var proto = ProtoOf(skillId);
        if (proto is null || proto.Type == 0 || !IsLearnableSkill(skillId) ||
            !_skills.TryGetValue(skillId, out var skill) || skill.MasterType != ESkillMasterType.GRAND_MASTER)
        {
            return false;
        }

        var grade = Math.Min(9, (int)(skill.Level - ESkillLevel.GRAND_MASTER_G1));
        var reads = ++skill.GrandMasterReads;
        var count = GrandMasterBookCount[grade];
        if (_player.HasAffect(BookReadBonusAffect)) count = (count + 1) / 2;

        var success = _player.Random.Next(1, count + 1) == 2;
        if (reads < GrandMasterMinReads[grade]) success = false;
        if (reads > GrandMasterMaxReads[grade]) success = true;

        var level = skill.Level;
        if (success) SkillUp(skillId, ESkillLevelMethod.QUEST);
        skill.NextReadTime = (int)now + _player.Random.Next(28800, 43201);
        return skill.Level != level;
    }

    /// <summary>The original's affect numbers, given by USE_AFFECT items (71094 and 71001)</summary>
    internal const uint BookReadBonusAffect = 512, NoBookDelayAffect = 513;

    public void SetSkillNextReadTime(ESkill skillId, int time)
    {
        if (!skillId.IsDefined())
        {
            return;
        }

        if (!_skills.TryGetValue(skillId, out var skill)) return;

        skill.NextReadTime = time;
    }

    private void SendSkillLevelsPacket()
    {
        // a reset took the skill away: the client is not left thinking it is on
        if (_player.ComboOn && (int)GetSkillLevel(ESkill.COMBO) == 0) _player.SetCombo(false);

        var levels = new SkillLevels();
        for (var i = 0; i < SKILL_MAX_NUM; i++)
        {
            levels.Skills[i] = new PlayerSkill
            {
                Level = ESkillLevel.UNLEARNED, MasterType = ESkillMasterType.NORMAL, NextReadTime = 0
            };
        }

        for (var i = 0; i < _skills.Count; i++)
        {
            var skill = _skills.ElementAt(i);

            if (WardAndBoost.IsOurs(skill.Key) && !_skillsOptions.WardAndBoost.Enabled) continue;

            levels.Skills[(byte)skill.Key] = new PlayerSkill
            {
                Level = skill.Value.Level,
                MasterType = skill.Value.MasterType,
                NextReadTime = skill.Value.NextReadTime
            };
        }

        _player.Connection.Send(levels);
    }

    /// <summary>
    /// A new character has no skill group yet (UNKNOWN = 0, which IsDefined() accepts), and SkillList is
    /// indexed with SkillGroup - 1
    /// </summary>
    /// <summary>The job without gender (0..3): what <see cref="SkillList"/> and skill types are indexed by.</summary>
    private int JobIndex => (int)_player.Player.PlayerClass.GetClass();

    internal bool HasSkillGroup => _player.Player.SkillGroup is ESkillGroup.BRANCH_A or ESkillGroup.BRANCH_B && JobIndex < JOB_MAX_NUM;

    /// <summary>The Lycan has one path, and only while his skills exist (the class is on)</summary>
    private bool HasPath(ESkillGroup group) => _player.Player.PlayerClass.GetClass() != EPlayerClass.LYCAN ||
                                               group == ESkillGroup.BRANCH_A && _skillManager.GetSkill(ESkill.SHRED) is not null;

    /// <summary>The class skills of his path that have a level: what a Skill Reset Document can give back</summary>
    internal List<ESkill> Forgettable()
    {
        var known = new List<ESkill>(SKILL_COUNT);
        if (!HasSkillGroup) return known;
        for (var i = 0; i < SKILL_COUNT; i++)
        {
            var id = SkillList[JobIndex, (byte)_player.Player.SkillGroup - 1, i];
            if (id != 0 && _skills.TryGetValue(id, out var skill) && skill.Level != ESkillLevel.UNLEARNED &&
                // only what points raise gives points back
                ((_skillManager.GetSkill(id)?.Flags ?? 0) & ESkillFlags.DISABLE_BY_POINT_UP) == 0) known.Add(id);
        }

        return known;
    }

    /// <summary>The name in the skill table, without the marks of a dialog script</summary>
    internal string NameOf(ESkill id) =>
        (_skillManager.GetSkill(id)?.Name is { Length: > 0 } name ? name : id.ToString()).Replace(';', ' ').Replace('|', ' ').Replace(']', ' ');

    private void AssignDefaultActiveSkills()
    {
        if (!HasSkillGroup) return;

        for (var i = 0; i < SKILL_COUNT; i++)
        {
            var skill = SkillList[JobIndex, (byte)_player.Player.SkillGroup - 1, i];
            if (skill == 0) continue;

            _skills[skill] = new Skill
            {
                Level = ESkillLevel.UNLEARNED,
                MasterType = ESkillMasterType.NORMAL,
                NextReadTime = 0,
                SkillId = skill,
                PlayerId = _player.Player.Id,
            };
        }
    }

    private void AssignDefaultPassiveSkills()
    {
        foreach (var skill in PassiveSkillIds)
        {
            _skills[skill] = new Skill
            {
                Level = ESkillLevel.UNLEARNED,
                MasterType = ESkillMasterType.NORMAL,
                NextReadTime = 0,
                SkillId = skill,
                PlayerId = _player.Player.Id,
            };
        }
    }
}