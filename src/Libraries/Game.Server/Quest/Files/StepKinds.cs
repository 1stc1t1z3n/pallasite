using Pallasite.API.Core.Models;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest.Files;

/// <summary>
/// What a kind of step is: whether it counts (a number in its flag) or is done once (the flag is 1), and the events it listens to. Each kind owns its reading
/// of the events; <see cref="FileQuest"/> keeps the order of the steps, the turn-in and the reward. A new kind is a new class here and a name in the reader
/// </summary>
internal interface IQuestStepKind
{
    /// <summary>Whether the step's flag is a count up to <see cref="StepDef.Count"/>; otherwise it is 0 or 1</summary>
    bool Counts { get; }

    /// <summary>Called once for each part of each step, when the quest is set up for a player</summary>
    void Register(FileQuest quest, StepDef step, StepDef part);

    /// <summary>The state of the step is not its flag: it is never done by the flag, and it is left by its events (<c>equip</c>)</summary>
    bool Manual => false;

    /// <summary>What the NPC does when the player talks to it in this step instead of the turn-in: true when it did it</summary>
    Task<bool> TalkAsync(FileQuest quest, StepDef step) => Task.FromResult(false);
}

internal static class StepKinds
{
    private static readonly KillStep Kill = new();
    private static readonly DuelStep Duel = new();
    private static readonly DeliverStep Deliver = new();
    private static readonly AllStep All = new();
    private static readonly PartyKillStep PartyKill = new();
    private static readonly BuyStep Buy = new();
    private static readonly EquipStep Equip = new();

    public static IQuestStepKind Of(StepKind kind) => kind switch
    {
        StepKind.Kill => Kill,
        StepKind.Duel => Duel,
        StepKind.Deliver => Deliver,
        StepKind.PartyKill => PartyKill,
        StepKind.Buy => Buy,
        StepKind.Equip => Equip,
        _ => All,
    };
}

internal sealed class AllStep : IQuestStepKind
{
    public bool Counts => false;

    public void Register(FileQuest quest, StepDef step, StepDef part)
    {
    }
}

/// <summary>Monsters killed: those asked for, or the entry chosen by level (the flag <c>kind</c>)</summary>
internal sealed class KillStep : IQuestStepKind
{
    public bool Counts => true;

    public void Register(FileQuest quest, StepDef step, StepDef part) =>
        quest.OnEvent(QuestEventKind.Kill, e => KillAsync(quest, step, part, e), e => Asks(quest, part, e.Id));

    private static bool Asks(FileQuest quest, StepDef part, uint monster) =>
        part.Levels.Length == 0 ? Array.IndexOf(part.Monsters, monster) >= 0
            : part.Levels.FirstOrDefault(l => l.Monsters[0] == (uint)quest.Progress.GetFlag("kind"))?.Monsters.Contains(monster) == true;

    private static Task KillAsync(FileQuest quest, StepDef step, StepDef part, QuestEventArgs e)
    {
        if (quest.Progress.Name != step.Id || e.Called && !part.Called) return Task.CompletedTask;
        if (quest.Progress.GetFlag(part.Flag) < part.Count) quest.Progress.AddFlag(part.Flag, 1);
        quest.Raised(step);
        return Task.CompletedTask;
    }
}

/// <summary>A duel won against a player of at least the level asked (and of another account, when the file says so)</summary>
internal sealed class DuelStep : IQuestStepKind
{
    public bool Counts => false;

    public void Register(FileQuest quest, StepDef step, StepDef part) =>
        quest.OnEvent(QuestEventKind.DuelEnd, e => WonAsync(quest, step, part, e), e => e.Other is not null);

    private static Task WonAsync(FileQuest quest, StepDef step, StepDef part, QuestEventArgs e)
    {
        if (quest.Progress.Name != step.Id || quest.Progress.GetFlag(part.Flag) != 0) return Task.CompletedTask;
        if (e.Other!.Player.Level >= part.OpponentLevel && (!part.OtherAccount || e.Other.Player.AccountId != quest.Who.Player.AccountId)) quest.Progress.SetFlag(part.Flag, 1);
        quest.Raised(step);
        return Task.CompletedTask;
    }
}

/// <summary>An item dragged onto an NPC: only the item the step still wants, so the NPC's own work (refining) goes on for the others</summary>
internal sealed class DeliverStep : IQuestStepKind
{
    public bool Counts => true;

    public void Register(FileQuest quest, StepDef step, StepDef part) =>
        quest.OnGive(part.Npc!, (_, item, _) => quest.HandOverAsync(step, part, item),
            (_, item, _) => quest.Progress.Name == step.Id && item.ItemId == part.Item && quest.Progress.GetFlag(part.Flag) < part.Count);
}

/// <summary>
/// A monster killed by a player whose group has at least <see cref="StepDef.Members"/> members online, alive, near the victim and taking part (a kill alone counts
/// nothing). The monster tells its kill to every group that hit it, so groups do not queue for one of the few stones of a map
/// </summary>
internal sealed class PartyKillStep : IQuestStepKind
{
    public bool Counts => false;

    public void Register(FileQuest quest, StepDef step, StepDef part) =>
        quest.OnEvent(QuestEventKind.Kill, e => FellAsync(quest, step, part, e), e => e.Called == false && Array.IndexOf(part.Monsters, e.Id) >= 0);

    private static Task FellAsync(FileQuest quest, StepDef step, StepDef part, QuestEventArgs e)
    {
        if (quest.Progress.Name != step.Id || quest.Progress.GetFlag(part.Flag) != 0 || e.Victim is null) return Task.CompletedTask;
        if (quest.Who is PlayerEntity p && p.NearPartyMembers(e.Victim, new PlayerEntity?[PartyData.MaxMembers]) >= part.Members)
        {
            quest.Progress.SetFlag(part.Flag, 1);
            quest.Raised(step);
        }

        return Task.CompletedTask;
    }
}

/// <summary>An item bought at any shop (the event comes after the shop took the yang): the step is done once, and the quest moves on at once when it is <c>auto</c></summary>
internal sealed class BuyStep : IQuestStepKind
{
    public bool Counts => false;

    public void Register(FileQuest quest, StepDef step, StepDef part) =>
        quest.OnEvent(QuestEventKind.ShopBuy, _ => BoughtAsync(quest, step, part), e => e.Id == part.Item);

    private static Task BoughtAsync(FileQuest quest, StepDef step, StepDef part)
    {
        if (quest.Progress.Name != step.Id || quest.Progress.GetFlag(part.Flag) != 0) return Task.CompletedTask;
        quest.Progress.SetFlag(part.Flag, 1);
        quest.Raised(step);
        return Task.CompletedTask;
    }
}

/// <summary>
/// An item put on: the one that <c>gives</c> names for the class of the player. Talking to the NPC while it is not worn says to wear it; once, if he has none
/// (sold or thrown away), it is given again (the step's flag marks it); the next time it says to buy one
/// </summary>
internal sealed class EquipStep : IQuestStepKind
{
    public bool Counts => false;

    public bool Manual => true;

    public void Register(FileQuest quest, StepDef step, StepDef part) =>
        quest.OnEvent(QuestEventKind.Equip, _ => { quest.MoveOn(step); return Task.CompletedTask; }, e => quest.Progress.Name == step.Id && quest.Wanted(step).Contains(e.Id));

    public async Task<bool> TalkAsync(FileQuest quest, StepDef step)
    {
        if (quest.Holds(step))
        {
            if (step.Missing is { } wear) quest.Speak(wear);
        }
        else if (quest.Progress.GetFlag(step.Flag) == 0) await quest.GiveAgainAsync(step);
        else if (step.Lost is { } lost) quest.Speak(lost);
        return true;
    }
}
