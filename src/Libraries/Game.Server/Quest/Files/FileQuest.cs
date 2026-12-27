using Pallasite.API.Extensions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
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
            RegisterNpcClickEvent(name, definition.Npcs[name], (_, vid) => TalkAsync(vid), _ => Answers(name));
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

    /// <summary>The step is done by the answer of the dialog: the quest moves on and the NPC says what the next step asks (its <c>where</c>)</summary>
    internal void Chosen(StepDef step, bool chat = false, bool say = true)
    {
        var index = Array.IndexOf(definition.Steps, step);
        if (State.Name != step.Id || index + 1 >= definition.Steps.Length || !State.TryTransition(step.Id, definition.Steps[index + 1].Id)) return;
        var next = definition.Steps[index + 1];
        if (say) SayWhere(next, chat);
        // a point already spent in a skill of the path counts at once: the player may have raised it before the choice
        if (next.Kind == StepKind.SkillUp && HasPathPoint())
        {
            State.SetFlag(next.Flag, 1);
            Raised(next);
        }
    }

    /// <summary>The lines of the step's <c>where</c>: in the dialog, or as chat lines when nobody talks to the player (the choice was made in the window)</summary>
    internal void SayWhere(StepDef step, bool chat)
    {
        var lines = step.Kind == StepKind.SkillUp && step.Counted.Length > 0 && HasPathPoint() ? step.Counted : step.Where;
        foreach (var key in lines)
        {
            if (chat) Player.SendChatInfo(Say(Mapped(key)));
            else Line(Mapped(key));
        }
    }

    /// <summary>The step after <paramref name="step"/></summary>
    internal StepDef? Next(StepDef step)
    {
        var index = Array.IndexOf(definition.Steps, step);
        return index + 1 < definition.Steps.Length ? definition.Steps[index + 1] : null;
    }

    /// <summary>The choice is being made in the dialog now: the event of the group does not speak, the dialog does</summary>
    internal bool Choosing { get; set; }

    /// <summary>A skill of the path of the player has at least one point (the six skills of his class and group)</summary>
    internal bool HasPathPoint()
    {
        var group = (byte)Player.Player.SkillGroup;
        if (group is not (1 or 2)) return false;
        var first = ClassKey switch { "warrior" => 0, "ninja" => 30, "sura" => 60, _ => 90 } + (group == 1 ? 1 : 16);
        for (var id = first; id < first + 6; id++) if (Player.Skills[(ESkill)id] is { Level: > 0 }) return true;
        return false;
    }

    /// <summary>A step that cannot hold (the player has no skill path any more) goes back to the one before; the step it went back to, or null</summary>
    internal StepDef? MoveBack(StepDef step)
    {
        var index = Array.IndexOf(definition.Steps, step);
        return index > 0 && State.Name == step.Id && State.TryTransition(step.Id, definition.Steps[index - 1].Id) ? definition.Steps[index - 1] : null;
    }

    /// <summary>The vid of the NPC the player clicked last</summary>
    internal uint TalkingTo { get; private set; }

    /// <summary>The class of the player as the files name it</summary>
    internal string ClassKey => ClassName(Player.Player.PlayerClass.GetClass());

    internal bool IsFinished(StepDef step) => Finished(step);

    internal Task SayAsync(string[][] pages, params object[] args) => SayPagesAsync(pages, QuestPageState.Running, args);

    internal string Said(string key) => Say(key);

    internal async Task<int> AskAsync(params string[] options) => await ChoiceAsync(false, options);

    /// <summary>
    /// What the answers of the dialog took time to change, looked at again after the last one (as the founding of a guild does): alive, no trade, shop or warp,
    /// near the person who asked, the level of the quest, and no skill path yet
    /// </summary>
    internal bool StillThere() =>
        Player is PlayerEntity p && p.WhyNot(Activity.Found) is null or { Reason: Reason.Dialog } && p.WarpTo is null &&
        p.Map?.GetEntity(TalkingTo) is { } npc && npc.Map == p.Map && Player.DistanceTo(npc) <= SashWindow.MAX_DISTANCE &&
        p.Player.Level >= definition.Start.MinLevel && (byte)p.Player.SkillGroup == 0;

    /// <summary>One line of the file to the player (the dialog's page)</summary>
    internal void Speak(string key, params object[] args) => Line(key, args);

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
    private protected override IReadOnlyList<string> ArrowReads => definition.Start.After;

    protected override uint? ArrowNpc
    {
        get
        {
            // offered: the giver (when the level allows); counting: nobody, so that he does not walk home too early; all done: the person who takes the step in
            if (State.Name.Length == 0) return definition.Start.Npcs.FirstOrDefault(Answers) is { } giver && Player.Player.Level >= definition.Start.MinLevel ? definition.Npcs[giver] : null;
            return Active is { TurnIn: { } name } step && StepKinds.Of(step.Kind).Points(this, step) ? definition.Npcs[name] : null;
        }
    }

    private StepDef? Active => definition.StepNamed(State.Name);

    protected override bool CountsWhatIsCarried => Active is { } step && step.Parts.Any(p => p.Kind == StepKind.Deliver);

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

    private int _taking; // taken by a hand-over that has not left the bag yet: the panel does not count it twice

    /// <summary>What the panel counts: for a hand-over, what was handed and what the player carries of the item (the step is done only when it is handed over)</summary>
    private int Shown(StepDef part) => part.Kind == StepKind.Deliver
        ? Math.Min(part.Count, State.GetFlag(part.Flag) + Math.Max(0, Player.Inventory.Items.Where(i => i.ItemId == part.Item && !i.IsKey).Sum(i => (int)i.Count) - _taking))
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

        _taking += take; // the claws are counted by the step and still in the bag until the unit is done: the letter counts them once
        // the counter and the item go in one unit (the way a reward is paid): a stop between them cannot leave the credit without the item, or the item without the credit
        var before = State.GetFlag(part.Flag);
        var taken = false;
        try
        {
            taken = Player is PlayerEntity p && (await p.GrantAsync(new PlayerEntity.Grant([], Spend: item, SpendCount: (byte)take, InUnit: () => State.AddFlag(part.Flag, take),
                Undo: () => State.SetFlag(part.Flag, before)))).Done; // not a catch here: a failure after the commit (the cache) must keep the credit, the item is gone
        }
        finally
        {
            _taking -= take;
        }

        if (taken)
        {
            SendLetter(); // the item left the bag after the counter went up: what the line shows is the new count, not both
            await TurnInAsync(step);
        }
        Done();
    }

    private async Task TalkAsync(uint vid)
    {
        TalkingTo = vid;
        if (Resting)
        {
            // a player saved as done before the quest was daily is open again tomorrow: his day is today, saved at once
            if (State.Name == "done") State.TryTransition("done", "rest", ("day", (Player as PlayerEntity)?.QuestDay ?? 0));
            if (OpenAgain("day")) await BeginAsync();
            else Line(definition.Start.Rest!);
        }
        else if (State.Name.Length == 0) await BeginAsync();
        else await ContinueAsync();
        Done();
    }

    /// <summary>What the person of the step now in says to the player: the kind's own talk, or the turn in</summary>
    internal async Task ContinueAsync()
    {
        if (Active is { } step && !await StepKinds.Of(step.Kind).TalkAsync(this, step)) await TurnInAsync(step);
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
            if (!State.TryTransition(State.Name, first.Id, flags)) return;
            await SayPagesAsync(start.Pages, QuestPageState.Offered, words);
            await StepKinds.Of(first.Kind).BegunAsync(this, first);
            return;
        }

        // asked: the quest begins when he accepts, not when he reads
        await SayPagesAsync(start.Pages, QuestPageState.Offered, words);
        var answer = await ChoiceAsync(false, ask.Accept is null ? Say(Texts.Quests.Accept) : Say(ask.Accept), ask.NotNow is null ? Say(Texts.Quests.NotNow) : Say(ask.NotNow));
        if (answer != 0) Text(ask.Declined is null ? Say(Texts.Quests.Declined) : Say(ask.Declined));
        else if (StillOffered()) // what the offer asked is asked again: the reading took time
        {
            if (State.TryTransition(State.Name, first.Id, flags)) await StepKinds.Of(first.Kind).BegunAsync(this, first);
        }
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
            ShowPage(state, i + 1, pages.Length, keys, reward, definition.Start.MinLevel, args: args);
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
