using Pallasite.API.Core.Models;
using Pallasite.API.Game.Skills;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest;
using Pallasite.Game.Skills;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// The manuals, the Soul Stone+ and the removing scroll of the seventh and eighth skills (docs/design/combat/ward-and-boost.md). Every answer comes much
/// later than the click, so the item and the skills are looked at again before anything is used up
/// </summary>
public partial class PlayerEntity
{
    internal void AskWardAndBoost(ItemInstance item)
    {
        if (Dead || CurrentQuest is not null || Skills is not PlayerSkills skills || GetQuestInstance<WardAndBoostQuest>() is not { } window) return;
        var options = skills.WardOptions;
        if (!skills.HasSkillGroup)
        {
            this.SendText(Texts.Skills.WardNoPath);
            return;
        }

        var task = item.ItemId == options.WardManualId ? ChooseWardAsync(skills, window, item)
            : item.ItemId == options.BoostManualId ? LearnBoostAsync(skills, item)
            : item.ItemId == options.SoulStonePlusId ? TrainPassiveAsync(skills, window, item)
            : RemovePassivesAsync(skills, window, item);
        GameEventManager.RunWithoutWaiting(task, _logger);
    }

    private bool StillUsable(ItemInstance item) => !Dead && !LeftTheGame && GrandMasterTraining.Usable(this, item);

    private async Task ChooseWardAsync(PlayerSkills skills, WardAndBoostQuest window, ItemInstance manual)
    {
        if (skills.Chosen(boost: false) != ESkill.UNKNOWN)
        {
            this.SendText(Texts.Skills.WardAlready);
            return;
        }

        var chosen = await window.PickAsync(window.Word(Texts.Skills.WardWhich), [.. WardAndBoost.All.Select(r => skills.NameOf(r.Skill))]);
        if (chosen < 0 || !StillUsable(manual) || skills.Chosen(boost: false) != ESkill.UNKNOWN) return;
        await LearnFromManualAsync(skills, manual, WardAndBoost.All[chosen].Ward);
    }

    private async Task LearnBoostAsync(PlayerSkills skills, ItemInstance manual)
    {
        var ward = skills.Chosen(boost: false);
        if (ward == ESkill.UNKNOWN || skills.GetSkillLevel(ward) < PlayerSkills.SKILL_MAX_LEVEL) this.SendText(Texts.Skills.WardFirst);
        else if (skills.Chosen(boost: true) != ESkill.UNKNOWN) this.SendText(Texts.Skills.WardAlready);
        else if (skills.BoostOfPath() is var boost && boost == ESkill.UNKNOWN) this.SendText(Texts.Skills.CannotLearn); // no path, or a class with no boost
        else await LearnFromManualAsync(skills, manual, boost);
    }

    private async Task LearnFromManualAsync(PlayerSkills skills, ItemInstance manual, ESkill id)
    {
        if (SkillResetInFlight) return; // as the removing scroll: nothing changes in the skills while a reset is being written

        await UseOneAsync(manual,
            effect: () => SaveSkill(skills.Grant(id)),
            undo: () => skills.SetLevel(id, ESkillLevel.UNLEARNED));
        skills.Send();
        this.SendText(Texts.Skills.Learned);
    }

    private async Task TrainPassiveAsync(PlayerSkills skills, WardAndBoostQuest window, ItemInstance stone)
    {
        // the boost needs the ward at P, so only one of the two is ever at grand master
        var ward = skills.Chosen(boost: false);
        var id = skills.SoulStoneTrains(ward) ? ward : skills.Chosen(boost: true);
        if (!skills.SoulStoneTrains(id)) this.SendText(Texts.Skills.WardNothingToTrain);
        else if (!GrandMasterTraining.Ready(this)) this.SendText(Texts.Skills.WardNotReady);
        else if (GrandMasterTraining.Choose(this, id) is not { Cost: { } cost } choice) this.SendText(Texts.Skills.WardAlignment);
        else if (await window.PickAsync(Texts.Skills.WardTrain.Format(((Pallasite.API.Game.World.IPlayerEntity)this).Language, skills.NameOf(id), cost.Need), window.Word(Texts.Skills.ResetYes)) == 0 &&
                 StillUsable(stone) && await GrandMasterTraining.TrainAsync(this, stone, choice) == false)
        {
            this.SendText(Texts.Skills.WardTrainFailed);
        }
    }

    private async Task RemovePassivesAsync(PlayerSkills skills, WardAndBoostQuest window, ItemInstance scroll)
    {
        if (skills.Chosen(boost: false) == ESkill.UNKNOWN)
        {
            this.SendText(Texts.Skills.WardNothingToRemove);
            return;
        }

        if (await window.PickAsync(window.Word(Texts.Skills.WardRemove), window.Word(Texts.Skills.ResetYes)) != 0 ||
            !StillUsable(scroll) || SkillResetInFlight || RefusePointsWhileHeld() || skills.Chosen(boost: false) == ESkill.UNKNOWN)
        {
            return;
        }

        var held = new[] { skills.Chosen(boost: false), skills.Chosen(boost: true) }.Where(id => id != ESkill.UNKNOWN)
            .Select(id => (Skill)skills[id]!).ToArray();
        var before = held.Select(s => (s.Level, s.MasterType, s.NextReadTime, s.ReadsRequired, s.GrandMasterReads)).ToArray();
        var (wardPoints, boostPoints) = (window.Flags.GetFlag(PlayerSkills.WardPointsFlag), window.Flags.GetFlag(PlayerSkills.BoostPointsFlag));
        SkillResetInFlight = true; // the points cannot be spent before they are safe
        try
        {
            await UseOneAsync(scroll,
                effect: () =>
                {
                    skills.ForgetWardAndBoost();
                    AddPoint(EPoint.SKILL, wardPoints + boostPoints);
                    foreach (var skill in held) SaveSkill(skill);
                    SavePlayerSnapshot();
                },
                undo: () =>
                {
                    for (var i = 0; i < held.Length; i++)
                        (held[i].Level, held[i].MasterType, held[i].NextReadTime, held[i].ReadsRequired, held[i].GrandMasterReads) = before[i];
                    AddPoint(EPoint.SKILL, -(wardPoints + boostPoints));
                    window.Flags.SetFlag(PlayerSkills.WardPointsFlag, wardPoints);
                    window.Flags.SetFlag(PlayerSkills.BoostPointsFlag, boostPoints);
                });
        }
        finally
        {
            SkillResetInFlight = false;
        }

        skills.Send();
        this.SendPoints();
    }
}
