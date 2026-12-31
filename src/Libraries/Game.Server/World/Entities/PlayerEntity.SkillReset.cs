using Pallasite.API.Core.Models;
using Pallasite.API.Game.Skills;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest;
using Pallasite.Game.Skills;

namespace Pallasite.Game.World.Entities;

/// <summary>The Skill Reset Document: one class skill forgotten and its points back (docs/design/items/skill-reset-document.md)</summary>
public partial class PlayerEntity
{
    private const string MasterPromiseFlag = "master";

    /// <summary>A reset is being written: the points it gave back cannot be spent before they are safe</summary>
    internal bool SkillResetInFlight { get; private set; }

    private QuestState? ResetFlags => GetQuestInstance<SkillResetQuest>()?.Flags;

    /// <summary>
    /// A skill just raised to 17 with a point: true once after a reset, and the promise is spent. The caller makes it a Master and then
    /// saves it with <see cref="KeepPromised"/>
    /// </summary>
    internal bool HasMasterPromise => ResetFlags?.GetFlag(MasterPromiseFlag) > 0;

    /// <summary>The promise spent and what it gave, in one unit: a crash never keeps one without the other</summary>
    internal void KeepPromised(Skill skill)
    {
        using var unit = BeginWriteUnit();
        ResetFlags?.SetFlag(MasterPromiseFlag, 0);
        SaveSkill(skill);
        SavePlayerSnapshot(); // the point it took
    }

    /// <summary>The double-click: opens the window, one at a time, and returns at once (the answer comes in another packet)</summary>
    internal void AskSkillReset(ItemInstance document)
    {
        if (Dead || CurrentQuest is not null || GetQuestInstance<SkillResetQuest>() is not { } window) return;
        GameEventManager.RunWithoutWaiting(window.AskAsync(document), _logger);
    }

    /// <summary>
    /// The Book of Forgetfulness: one point off the class skill in its first socket, and the point is his again. Only a learned skill that is not
    /// a Master yet (public wiki); anything else keeps the book. The book, the skill and the points in one unit
    /// </summary>
    internal async Task ReadForgettingBookAsync(ItemInstance book)
    {
        if (Dead || SkillResetInFlight || Skills is not PlayerSkills skills) return;
        if (RefusePointsWhileHeld()) return;
        var id = (ESkill)book.Sockets[0];
        if (!skills.Forgettable().Contains(id) || skills[id] is not Skill skill)
        {
            this.SendText(Texts.Skills.ForgetNothing);
            return;
        }

        if (skill.MasterType != ESkillMasterType.NORMAL)
        {
            this.SendText(Texts.Skills.ForgetMaster);
            return;
        }

        ESkillLevel? read = null; // what the effect found: the skill is looked at again there
        var refused = false;
        SkillResetInFlight = true; // the point cannot be spent before it is safe
        try
        {
            await UseOneAsync(book,
                effect: () =>
                {
                    if (skills[id] is not Skill { MasterType: ESkillMasterType.NORMAL, Level: > ESkillLevel.UNLEARNED } now)
                    {
                        refused = true; // the throw leaves the unit unwritten and the book stays
                        throw new InvalidOperationException("the book has nothing to forget");
                    }

                    read = now.Level;
                    skills.SetLevel(id, now.Level - 1);
                    AddPoint(EPoint.SKILL, 1);
                    SaveSkill(now);
                    SavePlayerSnapshot();
                },
                undo: () =>
                {
                    if (read is not { } level) return;
                    skills.SetLevel(id, level);
                    SetPoint(EPoint.SKILL, (uint)Math.Max(0, (int)GetPoint(EPoint.SKILL) - 1));
                });
        }
        catch (InvalidOperationException) when (refused)
        {
            this.SendText(Texts.Skills.ForgetNothing);
            return;
        }
        finally
        {
            SkillResetInFlight = false;
        }

        skills.Send();
        this.SendPoints();
        this.SendText(Texts.Skills.Forgot, skills.NameOf(id));
    }

    /// <summary>One document, the skill, its points and the promise, in one unit. The answer may come much later: the document and the skill are looked at again</summary>
    internal async Task ResetSkillWithAsync(ItemInstance document, ESkill id)
    {
        if (Dead || document.Window != WindowType.INVENTORY || Inventory.GetItem((ushort)document.Position) != document || IsHeld(document) ||
            Skills is not PlayerSkills skills || ResetFlags is not { } flags || !skills.Forgettable().Contains(id) || skills[id] is not Skill skill)
        {
            return;
        }

        if (RefusePointsWhileHeld()) return;

        var (level, master, next, reads, points, promised) = (skill.Level, skill.MasterType, skill.NextReadTime, skill.ReadsRequired, 0, 0);
        SkillResetInFlight = true;
        var written = UseOneAsync(document,
            effect: () =>
            {
                (level, master, next, reads) = (skill.Level, skill.MasterType, skill.NextReadTime, skill.ReadsRequired);
                promised = flags.GetFlag(MasterPromiseFlag);
                var free = (int)GetPoint(EPoint.SKILL);
                skills.Reset(id);
                points = (int)GetPoint(EPoint.SKILL) - free;
                SaveSkill(skill);
                flags.SetFlag(MasterPromiseFlag, 1); // two resets do not add up
            },
            undo: () =>
            {
                (skill.Level, skill.MasterType, skill.NextReadTime, skill.ReadsRequired) = (level, master, next, reads);
                flags.SetFlag(MasterPromiseFlag, promised);
                // they may have been spent while the write was tried: never under zero
                SetPoint(EPoint.SKILL, (uint)Math.Max(0, (int)GetPoint(EPoint.SKILL) - points));
                skills.Send();
            });
        try
        {
            await written;
        }
        finally
        {
            SkillResetInFlight = false;
        }

        this.SendPoints();
    }
}
