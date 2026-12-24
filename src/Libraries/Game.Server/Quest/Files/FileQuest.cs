using Pallasite.API.Extensions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest.Files;

/// <summary>
/// The one class that runs a quest definition (docs/design/quests/quests-from-files.md): the same state (a name that is a step id, and flags named by the
/// steps), the same events and the same reward as the quests written in C#. It holds nothing of its own beyond the definition, which every player shares.
/// </summary>
internal sealed class FileQuest(QuestState state, IPlayerEntity player, QuestDefinition definition) : Quest(state, player)
{
    public QuestDefinition Definition => definition;

    public override void Init()
    {
        var npcs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in definition.Start.Npcs) npcs.Add(name);
        foreach (var step in definition.Steps) if (step.TurnIn is not null) npcs.Add(step.TurnIn);
        foreach (var name in npcs)
        {
            RegisterNpcClickEvent(name, definition.Npcs[name], (_, _) => TalkAsync(), _ => Answers(name));
        }

        foreach (var step in definition.Steps)
        {
            foreach (var part in step.Parts) StepKinds.Of(part.Kind).Register(this, step, part);

            foreach (var drop in step.Drops)
            {
                var stepName = step.Id;
                foreach (var monster in drop.Monsters) RegisterDrop(monster, drop.Item, drop.Percent, drop.Max, () => State.Name == stepName && !Finished(step));
            }
        }
    }

    internal QuestState Progress => State;

    /// <summary>The events of a step changed its flags: a step that is <c>auto</c> and done passes the quest to the next one, with no NPC to turn it in to</summary>
    internal void Raised(StepDef step)
    {
        if (!step.Auto || State.Name != step.Id || !Finished(step)) return;
        var index = Array.IndexOf(definition.Steps, step);
        if (index + 1 < definition.Steps.Length && State.TryTransition(step.Id, definition.Steps[index + 1].Id) && step.Tell is { } tell) Player.SendChatInfo(Say(tell)); // nothing else says where to go next
    }

    /// <summary>The events of a step that is left by them (<c>equip</c>) move the quest to the next step</summary>
    internal void MoveOn(StepDef step)
    {
        var index = Array.IndexOf(definition.Steps, step);
        if (State.Name == step.Id && index + 1 < definition.Steps.Length) State.TryTransition(step.Id, definition.Steps[index + 1].Id);
    }

    /// <summary>One line of the file to the player (the dialog's page)</summary>
    internal void Speak(string key) => Line(key);

    /// <summary>The items the step's <c>gives</c> names for the class of this player</summary>
    internal IEnumerable<uint> Wanted(StepDef step) => GivenOf(step.Gives).Select(i => i.Vnum);

    /// <summary>The player has one of them, in the bag or on his head</summary>
    internal bool Holds(StepDef step)
    {
        var wanted = Wanted(step).ToArray();
        return Player.Inventory.Items.Any(i => Array.IndexOf(wanted, i.ItemId) >= 0) || Player.Inventory.EquipmentWindow.Head is { } head && Array.IndexOf(wanted, head.ItemId) >= 0;
    }

    /// <summary>The item is given once more (it was sold or thrown away): the step's flag says it was, in the same unit as the gift</summary>
    internal async Task GiveAgainAsync(StepDef step)
    {
        var paid = await CompleteAsync(step.Id, step.Id, new QuestReward(Items: GivenOf(step.Gives)), () => State.SetFlag(step.Flag, 1));
        if (paid == QuestRewardResult.Granted) await SayPagesAsync(step.Pages, QuestPageState.Running, NamesOf(step.Gives));
        else if (step.Full is { } full && step.Busy is { } busy) Line(paid == QuestRewardResult.NoSpace ? full : busy);
    }

    /// <summary>The names of the items a step gives for this player's class, in his language, for <c>{0}</c> of the pages</summary>
    private object[] NamesOf(ItemDef[] gives) =>
        [.. GivenOf(gives).Select(i => (object)(Files?.Names?.NameOf(MarkKind.Item, i.Vnum.ToString(System.Globalization.CultureInfo.InvariantCulture)) ?? ""))];

    internal IPlayerEntity Who => Player;

    internal void OnEvent(QuestEventKind kind, Func<QuestEventArgs, Task> callback, Func<QuestEventArgs, bool> condition) => RegisterEvent(kind, callback, condition);

    internal void OnGive(string npc, Func<IPlayerEntity, ItemInstance, byte, Task> callback, Func<IPlayerEntity, ItemInstance, byte, bool> condition) =>
        RegisterNpcGiveEvent(npc, definition.Npcs[npc], callback, condition);

    /// <summary>
    /// The arrow, with no word in the file: over the giver while the quest is offered to this player, over the person who takes the step in once all of it is done
    /// (the way back is then the last line of the panel); nothing while the step still counts
    /// </summary>
    protected override uint? ArrowNpc
    {
        get
        {
            // offered: the giver (when the level allows); counting: nobody, so that he does not walk home too early; all done: the person who takes the step in
            if (State.Name.Length == 0) return definition.Start.Npcs.FirstOrDefault(Answers) is { } giver && Player.Player.Level >= definition.Start.MinLevel ? definition.Npcs[giver] : null;
            return Active is { TurnIn: { } name } step && Finished(step) ? definition.Npcs[name] : null;
        }
    }

    private StepDef? Active => definition.StepNamed(State.Name);

    private bool BeginsHere => State.Name.Length == 0 && definition.Start.After.All(QuestDone);

    /// <summary>A daily quest between its rounds. A player saved as <c>done</c> by a version where it was not daily is read the same way (see <see cref="TalkAsync"/>)</summary>
    private bool Resting => definition.Start.Daily && State.Name is "rest" or "done";

    /// <summary>Whether the NPC <paramref name="name"/> has something to say to this player now: it begins the quest, or takes the step he is in</summary>
    private bool Answers(string name)
    {
        if (Resting) return definition.Start.Npcs.Contains(name);
        if (State.Name.Length != 0) return Active?.TurnIn == name;
        var start = definition.Start;
        // under the level the person says so (tooLow) or, with nothing to say, stays silent and lets the others answer
        return BeginsHere && start.Npcs.Contains(name) && (start.MaxLevel == 0 || Player.Player.Level <= start.MaxLevel)
            && (start.MinLevel == 0 || start.TooLow is not null || Player.Player.Level >= start.MinLevel);
    }

    protected override IReadOnlyList<QuestStep>? Steps
    {
        get
        {
            if (Active is not { } step) return null;
            List<QuestStep>? shown = null;
            foreach (var part in step.Parts)
            {
                if (part.Shows is not { } shows) continue;
                shown ??= new List<QuestStep>(step.Parts.Length);
                shown.Add(new QuestStep(shows.Kind, shows.Text, Shown(part), shows.Total > 0 ? shows.Total : Total(part)));
            }

            // all of it done: the last line is the way back to the person who takes the step in
            if (step.Back is { } back && Finished(step))
            {
                shown ??= new List<QuestStep>(1);
                shown.Add(new QuestStep(QuestStepKind.Person, back, 0, 1));
            }

            return shown;
        }
    }

    private static bool Counts(StepDef part) => StepKinds.Of(part.Kind).Counts;

    private static int Total(StepDef part) => Counts(part) ? part.Count : 1;

    /// <summary>What the panel counts: for a hand-over, what was handed and what the player carries of the item (the step is done only when it is handed over)</summary>
    private int Shown(StepDef part) => part.Kind == StepKind.Deliver
        ? Math.Min(part.Count, State.GetFlag(part.Flag) + Player.Inventory.Items.Where(i => i.ItemId == part.Item).Sum(i => (int)i.Count))
        : Done(part);

    /// <summary>A part the player still has to do: a talk is done by the click that takes the step in</summary>
    private bool Open(StepDef part) => part.Kind != StepKind.Talk && Done(part) < Total(part);

    private static bool Manual(StepDef part) => StepKinds.Of(part.Kind).Manual;

    private int Done(StepDef part) => Manual(part) ? 0 : Counts(part) ? Math.Min(part.Count, State.GetFlag(part.Flag)) : State.GetFlag(part.Flag) != 0 ? 1 : 0;

    private bool Finished(StepDef step)
    {
        foreach (var part in step.Parts) if (Open(part)) return false;
        return true;
    }

    /// <summary>
    /// An item dragged onto the NPC. The client drags a stack with a count of 1, so what is taken is what the step still lacks from that stack, whatever count the
    /// packet carried. The counter and the item go in one unit (<see cref="PlayerEntity.GrantAsync"/>), decided in one step with no await, so two handovers at one instant
    /// cannot take more than the step asks, and a refused write leaves both as they were. What was not needed stays in the bag
    /// </summary>
    internal async Task HandOverAsync(StepDef step, StepDef part, ItemInstance item)
    {
        var take = Math.Min((int)item.Count, part.Count - State.GetFlag(part.Flag));
        if (take <= 0)
        {
            Done();
            return;
        }

        // the counter and the item go in one unit (the way a reward is paid): a stop between them cannot leave the credit without the item, or the item without the credit
        var credited = false;
        var taken = false;
        try
        {
            taken = Player is PlayerEntity p && (await p.GrantAsync(new PlayerEntity.Grant([], Spend: item, SpendCount: (byte)take, InUnit: () =>
            {
                State.AddFlag(part.Flag, take);
                credited = true;
            }))).Done;
        }
        catch
        {
            if (credited) State.AddFlag(part.Flag, -take); // the unit was refused: nothing was taken, so nothing stays counted
            throw;
        }

        if (taken) await TurnInAsync(step);
        Done();
    }

    private async Task TalkAsync()
    {
        if (Resting)
        {
            // a player saved as done before the quest was daily is open again tomorrow: his day is today, saved at once
            if (State.Name == "done") State.TryTransition("done", "rest", ("day", (Player as PlayerEntity)?.QuestDay ?? 0));
            if (OpenAgain("day")) await BeginAsync();
            else Line(definition.Start.Rest!);
        }
        else if (State.Name.Length == 0) await BeginAsync();
        else if (Active is { } step && !await StepKinds.Of(step.Kind).TalkAsync(this, step)) await TurnInAsync(step);
        Done();
    }

    /// <summary>The conditions of the offer, as the NPC asked them when he began to speak: for a daily quest that the day is still open, for the others the level and the quests before</summary>
    private bool StillOffered()
    {
        var start = definition.Start;
        if (Resting ? !OpenAgain("day") : !BeginsHere) return false;
        var level = Player.Player.Level;
        return (start.MinLevel == 0 || level >= start.MinLevel) && (start.MaxLevel == 0 || level <= start.MaxLevel);
    }

    private async Task BeginAsync()
    {
        var start = definition.Start;
        if (start.MinLevel > 0 && Player.Player.Level < start.MinLevel) // answered only with a text for it (Answers)
        {
            if (start.TooLow is not null) Line(start.TooLow);
            return;
        }

        var first = definition.Steps[0];
        var chosen = first.Parts.Select(p => p.Levels).FirstOrDefault(l => l.Length > 0);
        var level = chosen?.FirstOrDefault(l => l.Max == 0 || Player.Player.Level <= l.Max);
        // a repeat starts from nothing: the counters of the first step are put to 0 in the same change (what the last round left stays out)
        var flags = first.Parts.Where(Counts).Select(p => (p.Flag, 0)).Concat(level is null ? [] : [("kind", (int)level.Monsters[0])]).Concat(start.Flags ?? []).ToArray();
        object[] words = level is null ? [] : [Say(level.Text)];
        if (start.Ask is not { } ask)
        {
            if (State.TryTransition(State.Name, first.Id, flags)) await SayPagesAsync(start.Pages, QuestPageState.Offered, words);
            return;
        }

        // asked: the quest begins when he accepts, not when he reads
        await SayPagesAsync(start.Pages, QuestPageState.Offered, words);
        var answer = await ChoiceAsync(false, ask.Accept is null ? Say(Texts.Quests.Accept) : Say(ask.Accept), ask.NotNow is null ? Say(Texts.Quests.NotNow) : Say(ask.NotNow));
        if (answer != 0) Text(ask.Declined is null ? Say(Texts.Quests.Declined) : Say(ask.Declined));
        else if (StillOffered()) State.TryTransition(State.Name, first.Id, flags); // what the offer asked is asked again: the reading took time
        else if (Player.Player.Level < start.MinLevel && start.TooLow is { } low) Line(low); // he reads why
        else Text(Say(Texts.Quests.NoLongerOffered));
    }

    /// <summary>A key ending in <c>.{map}</c> is the text of the map the player is on, or the key without it where the map has none</summary>
    private string Mapped(string key)
    {
        if (!key.EndsWith(MapKey.Suffix, StringComparison.Ordinal)) return key;
        var plain = key[..^MapKey.Suffix.Length];
        var onMap = $"{plain}.{Player.Map?.Name}";
        return Files?.Find(State.QuestId, onMap) is not null ? onMap : plain;
    }

    /// <summary>The pages one after the other, the player pressing Next between them</summary>
    private async Task SayPagesAsync(string[][] pages, QuestPageState state, params object[] args)
    {
        var reward = state != QuestPageState.Running ? RewardOf(definition.Reward) : null; // the offer shows what it pays, the paid page what was paid
        for (var i = 0; i < pages.Length; i++)
        {
            if (i > 0) await NextAsync();
            var keys = pages[i].Select(Mapped).ToArray();
            ShowPage(state, i + 1, pages.Length, keys, reward, definition.Start.MinLevel);
            foreach (var key in keys) Line(key, args);
        }
    }

    private async Task TurnInAsync(StepDef step)
    {
        var undone = false;
        foreach (var part in step.Parts)
        {
            if (!Open(part)) continue;
            undone = true;
            if (Counts(part)) { if (part.Left is not null) Line(part.Left, part.Count - State.GetFlag(part.Flag)); }
            else if (part.Missing is not null) Line(part.Missing);
        }

        if (undone)
        {
            foreach (var key in step.Where) Line(Mapped(key));
            return;
        }

        var index = Array.IndexOf(definition.Steps, step);
        var last = index + 1 >= definition.Steps.Length;
        var daily = definition.Start.Daily;
        var next = !last ? definition.Steps[index + 1].Id : daily ? "rest" : "done";
        Action? alongside = last && daily ? () => MarkToday("day") : null;
        if (last && definition.Reward?.ServerFlag is { } serverFlag)
        {
            var name = serverFlag.Replace("{empire}", ((byte)Player.Player.Empire).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            alongside += () => (Player as PlayerEntity)?.ServerFlags?.Add(name); // in the unit of the reward: both are written, or neither
        }

        var gives = !last && step.Gives.Length > 0 ? new QuestReward(Items: GivenOf(step.Gives)) : null;
        var paid = await CompleteAsync(step.Id, next, last ? RewardOf(definition.Reward) : gives, alongside);
        if (paid == QuestRewardResult.Granted)
        {
            if (last && definition.Reward?.Notice is { } notice) Ring(notice);
            if (last && definition.Reward is { } done)
            {
                await SayPagesAsync(done.Pages, QuestPageState.Ready);
                if (done.Late is { } late && Player.Player.Level < done.LateBelow) Line(late);
            }
            else if (!last) await SayPagesAsync(step.Pages, QuestPageState.Running, NamesOf(step.Gives));
        }
        else if (paid != QuestRewardResult.WrongState && (last ? definition.Reward?.Full : step.Full) is { } full && (last ? definition.Reward?.Busy : step.Busy) is { } busy) Line(paid == QuestRewardResult.NoSpace ? full : busy); // a second click after the paid reward says nothing
    }

    /// <summary>The players of the map read it, each in his language; the ones of the same minute after the first are counted, not announced</summary>
    private void Ring(NoticeDef notice)
    {
        if (Player is not PlayerEntity p || p.ServerFlags is not { } flags || Files is not { } files) return;
        if (p.Map is not { } map || !flags.Allow($"notice:{definition.Id}:{map.Name}", TimeSpan.FromMinutes(1), p.Time)) return;
        var empire = ((byte)p.Empire).ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var entity in map.Entities)
        {
            if (entity is not PlayerEntity reader) continue;
            var words = notice.With.Select(w => (object)files.Say(definition.Id, w.Replace("{empire}", empire, StringComparison.Ordinal), reader.Language, [])).ToArray();
            reader.SendChatNotice(files.Say(definition.Id, notice.Text, reader.Language, words));
        }
    }

    /// <summary>The reward of this player: the items for his class, and for his path where an item names one</summary>
    private QuestReward? RewardOf(RewardDef? reward)
    {
        if (reward is null) return null;
        var items = GivenOf(reward.Items);
        var experience = reward.PercentOfMissing > 0 && Player is PlayerEntity p ? (uint)(p.ExperienceMissing() * (ulong)reward.PercentOfMissing / 100) : reward.Experience;
        return new QuestReward(reward.Yang, experience, items);
    }

    private List<QuestRewardItem> GivenOf(ItemDef[] defs)
    {
        var job = Player.Player.PlayerClass.GetClass();
        var path = Player.Player.SkillGroup;
        var items = new List<QuestRewardItem>(defs.Length);
        foreach (var item in defs)
        {
            if (item.Classes.Length > 0 && Array.IndexOf(item.Classes, ClassName(job)) < 0) continue;
            if (item.Paths.Length > 0 && Array.IndexOf(item.Paths, PathName(path)) < 0) continue;
            items.Add(new QuestRewardItem(item.Item, item.Count));
        }

        return items;
    }

    private static string ClassName(EPlayerClass job) => job switch
    {
        EPlayerClass.NINJA => "ninja",
        EPlayerClass.SURA => "sura",
        EPlayerClass.SHAMAN => "shaman",
        _ => "warrior",
    };

    private static string PathName(ESkillGroup path) => path switch
    {
        ESkillGroup.BRANCH_A => "a",
        ESkillGroup.BRANCH_B => "b",
        _ => "none",
    };
}
