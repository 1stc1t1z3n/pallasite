using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Quest;
using Pallasite.Game.Skills;

namespace Pallasite.Game.World.Entities;

/// <summary>The riding skills (137 to 140) and the Horse Riding Manual that gives their points (docs/design/characters/horse.md)</summary>
public partial class PlayerEntity
{
    private bool _readingManual;

    private const string PointsFlag = "points", NextFlag = "next";

    private QuestState? RidingFlags => GetQuestInstance<RidingSkillsQuest>()?.Flags;

    /// <summary>The riding points not spent yet</summary>
    internal int RidingPoints => RidingFlags?.GetFlag(PointsFlag) ?? 0;

    private void SetRidingPoints(int value) => RidingFlags?.SetFlag(PointsFlag, Math.Max(0, value));

    /// <summary>On a military horse (level 21 and up) and riding: the only place the riding skills work</summary>
    internal bool OnMilitaryHorse => MountVnum != 0 && Player.HorseLevel >= 21;

    /// <summary>The gate before a skill: the riding skills need the military horse and are then the only ones that work</summary>
    internal bool CannotUse(ESkill skill) => PlayerSkills.IsRidingSkill(skill)
        ? Dead || IsDisabled || _activeAffects.Exists(a => a.Type is PolymorphAffect) || !OnMilitaryHorse
        : CannotUseSkills;

    /// <summary>
    /// Reads the manual: always used up when it is read; 50 % gives one riding point and, only then, starts the wait. Refused (the manual stays) without a
    /// skill path, below the level, with too many points unspent, when every riding skill of the class is at its top, or while the wait lasts
    /// (the book that skips a wait works here). One unit holds the manual, the point and the wait, and the affect it used up.
    /// </summary>
    internal async Task ReadRidingManualAsync(ItemInstance item)
    {
        if (Skills is not PlayerSkills skills || RidingFlags is not { } flags || _readingManual) return; // one read at a time: the checks below hold until its write is done
        var o = HorseOptions;
        var now = (int)UtcNow.ToUnixTimeSeconds();
        var waiting = now < flags.GetFlag(NextFlag);
        if (!skills.HasSkillGroup) this.SendText(Texts.Horse.ManualNoPath);
        else if (GetPoint(EPoint.LEVEL) < o.ManualMinLevel) this.SendText(Texts.Horse.ManualNeedLevel, o.ManualMinLevel);
        else if (RidingPoints >= o.ManualMaxPoints) this.SendText(Texts.Horse.ManualTooManyPoints);
        else if (skills.RidingSkillsAreFull()) this.SendText(Texts.Horse.ManualAllDone);
        else if (waiting && !HasAffect(PlayerSkills.NoBookDelayAffect)) this.SendText(Texts.Horse.ManualWait, (flags.GetFlag(NextFlag) - now + 59) / 60);
        else
        {
            var skip = waiting; // the book that skips a wait is used up with the read
            var won = RollInclusive(1, 100) <= o.ManualChance;
            var next = flags.GetFlag(NextFlag);
            var wait = RollInclusive(o.ManualWaitMinHours, o.ManualWaitMaxHours) * 3600;
            _readingManual = true;
            try
            {
                await UseOneAsync(item, skip ? [.. AffectsToSave().Where(x => x.Type != PlayerSkills.NoBookDelayAffect)] : null,
                    won ? () =>
                    {
                        flags.SetFlag(PointsFlag, flags.GetFlag(PointsFlag) + 1); // added to what is there when the unit runs, not to what was read before
                        flags.SetFlag(NextFlag, now + wait);
                    } : null,
                    won ? () =>
                    {
                        flags.SetFlag(PointsFlag, Math.Max(0, flags.GetFlag(PointsFlag) - 1));
                        flags.SetFlag(NextFlag, next);
                    } : null);
            }
            finally
            {
                _readingManual = false;
            }

            if (skip) RemoveAffects(PlayerSkills.NoBookDelayAffect);
            this.SendText(won ? Texts.Horse.ManualWon : Texts.Horse.ManualFailed);
            if (won) this.SendPointChange(EPoint.HORSE_SKILL, 1);
        }
    }
}
