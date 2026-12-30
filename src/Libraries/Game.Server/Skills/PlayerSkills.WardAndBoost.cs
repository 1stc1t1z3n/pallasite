using Pallasite.API.Core.Models;
using Pallasite.API.Game.Skills;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Skills;

/// <summary>The seventh and eighth skills of one player: rows of the skill store like any other, with no row in the skill table</summary>
public partial class PlayerSkills
{
    internal Extensions.WardAndBoostOptions WardOptions => _skillsOptions.WardAndBoost;

    /// <summary>A book's chance before master, in percent: the wiki says "much lower" than the usual 35 and gives no number (our choice)</summary>
    private const int ChanceBeforeMaster = 20;

    internal const string WardPointsFlag = "ward_points", BoostPointsFlag = "boost_points";

    /// <summary>
    /// The row of the table, or for a ward or a boost (with the option on) one made of what they share with a class skill: skill points, books,
    /// master and grand master
    /// </summary>
    private SkillData? ProtoOf(ESkill id)
    {
        if (!WardAndBoost.IsOurs(id)) return _skillManager.GetSkill(id);
        return _skillsOptions.WardAndBoost.Enabled
            ? new SkillData
            {
                Id = id, Number = (int)id, Name = GrandMasterTraining.NameOf(id),
                Type = _player.Player.PlayerClass.GetClass() == EPlayerClass.LYCAN ? ESkillCategoryType.LYCAN_SKILLS : (ESkillCategoryType)(JobIndex + 1),
                MaxLevel = 1
            }
            : null;
    }

    /// <summary>His ward (or boost), or <see cref="ESkill.UNKNOWN"/></summary>
    internal ESkill Chosen(bool boost)
    {
        foreach (var row in WardAndBoost.All)
        {
            var id = boost ? row.Boost : row.Ward;
            if (GetSkillLevel(id) != ESkillLevel.UNLEARNED) return id;
        }

        return ESkill.UNKNOWN;
    }

    /// <summary>The boost of his path, or <see cref="ESkill.UNKNOWN"/> without one (the Lycan has none yet)</summary>
    internal ESkill BoostOfPath() => HasSkillGroup && _player.Player.PlayerClass.GetClass() != EPlayerClass.LYCAN
        ? WardAndBoost.All[JobIndex * 2 + (byte)_player.Player.SkillGroup - 1].Boost
        : ESkill.UNKNOWN;

    internal int BookChanceOf(ESkill id) => _skills.TryGetValue(id, out var skill) && skill.MasterType == ESkillMasterType.NORMAL ? ChanceBeforeMaster : 0;

    /// <summary>A soul stone (or its plus) can train it now: from grand master up to the last grade</summary>
    internal bool SoulStoneTrains(ESkill id) => WardAndBoost.IsOurs(id)
        ? _skillsOptions.WardAndBoost.Enabled && GetSkillLevel(id) is >= ESkillLevel.GRAND_MASTER_G1 and < SKILL_MAX_LEVEL
        : GrandMasterSkills().Contains(id);

    /// <summary>The first level, from a manual</summary>
    internal Skill Grant(ESkill id)
    {
        var skill = _skills.GetOrAdd(id, key => new Skill { SkillId = key, PlayerId = _player.Player.Id });
        SetLevel(id, (ESkillLevel)1);
        return skill;
    }

    private QuestState? PointFlags => _player.GetQuestInstance<Quest.WardAndBoostQuest>()?.Flags;

    /// <summary>
    /// A point went into a ward or a boost: counted, so that the removing scroll gives back the points and not what books taught. The level, the
    /// point and the count in one unit
    /// </summary>
    private void CountPoint(Skill skill)
    {
        var flag = skill.SkillId >= ESkill.BOOST_SWORD_SPIN ? BoostPointsFlag : WardPointsFlag;
        using var unit = _player.BeginWriteUnit();
        PointFlags?.SetFlag(flag, PointFlags.GetFlag(flag) + 1);
        _player.SaveSkill(skill);
        _player.SavePlayerSnapshot();
    }

    /// <summary>Unlearns both, with no points back: the callers give them back their own way, or take the class skills too</summary>
    internal void ForgetWardAndBoost()
    {
        foreach (var row in WardAndBoost.All)
        {
            foreach (var id in (ESkill[])[row.Ward, row.Boost])
            {
                if (!_skills.TryGetValue(id, out var skill) || skill.Level == ESkillLevel.UNLEARNED) continue;
                (skill.Level, skill.MasterType, skill.NextReadTime, skill.ReadsRequired, skill.GrandMasterReads) =
                    (ESkillLevel.UNLEARNED, ESkillMasterType.NORMAL, 0, 0, 0);
            }
        }

        if (PointFlags is { } flags && (flags.HasFlag(WardPointsFlag) || flags.HasFlag(BoostPointsFlag)))
        {
            flags.SetFlag(WardPointsFlag, 0);
            flags.SetFlag(BoostPointsFlag, 0);
        }
    }

    private int WardedAndBoosted(int damage, ESkill skill, PlayerEntity victim)
    {
        foreach (var row in WardAndBoost.All)
        {
            if (row.Skill != skill) continue;
            var options = _skillsOptions.WardAndBoost;
            return WardAndBoost.Damage(damage, (int)GetSkillLevel(row.Boost), options.BoostMaxPercent,
                victim.Skills is PlayerSkills theirs ? (int)theirs.GetSkillLevel(row.Ward) : 0, options.WardMaxPercent);
        }

        return damage;
    }
}
