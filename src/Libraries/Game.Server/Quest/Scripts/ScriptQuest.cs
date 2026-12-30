using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Features;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest.Files;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest.Scripts;

/// <summary>
/// The one class that runs a script (docs/design/quests/quest-language.md): the same state, events, dialogs and payment as every other quest. It holds nothing of
/// a player but his state. Everything runs on the tick; only a talk waits, for the player's own answer
/// </summary>
internal sealed class ScriptQuest(QuestState state, IPlayerEntity player, ScriptDefinition script) : Quest(state, player)
{
    private const int LinesOfAPage = 6, MaxAnswers = 20;

    private enum Flow { On, End, Again }

    private string? _stepName;
    private ScriptStep? _step;
    internal uint TalkingTo { get; private set; }
    private PlayerEntity?[]? _near; // made at the first kill that counts for a party, and used again
    private IDisposable? _limit;
    private bool _choosing; // the script itself sets the skill path now: it does not hear its own act

    /// <summary>A line for the log of the server when an event was cut by the fuse; set by the quest manager</summary>
    internal Action<string>? Complain { get; set; }

    /// <summary>The step the player is in, or null: before the start, at the end, or in one that the script does not have</summary>
    private ScriptStep? Step
    {
        get
        {
            if (!ReferenceEquals(_stepName, State.Name))
            {
                _stepName = State.Name;
                _step = script.StepNamed(State.Name);
            }

            return _step;
        }
    }

    public override void Init()
    {
        if (script.Repeats && State.Name is "done" or "rest") State.SetName(""); // it ended before the script said 'repeats'
        if (script.EachTime && !State.IsEmpty && State.GetFlag(ScriptDefinition.RoundAt) is var accepted && (accepted == 0 || State.Name == "done")) // from before the script said 'each time': as if he had accepted now, so that nothing opens again in this period
            State.TryTransition(State.Name, State.Name == "done" ? "rest" : State.Name, (ScriptDefinition.RoundAt, accepted == 0 ? Now : accepted));
        if (script.Hunts.Length > 0 && State.Name is "" or "done" && (Hunt is null ? "done" : "") is var now && now != State.Name) State.SetName(now); // the script has other hunts than when he did his last one
        foreach (var name in script.Steps.SelectMany(s => s.Talks.Keys).Concat(script.From.Length == 0 ? [] : [script.From]).Distinct(StringComparer.Ordinal))
            foreach (var npc in script.Names[name]) RegisterNpcClickEvent(name, npc, (_, vid) => TalkAsync(name, vid), _ => Answers(name),
                step: () => Step is { } step && step.Talks.ContainsKey(name) ? _heard?.Contains((step, name)) == true : null);

        var goals = script.Steps.SelectMany(s => s.Goals).ToArray();
        if (goals.Any(g => g.Kind == GoalKind.Kill)) RegisterEvent(QuestEventKind.Kill, KilledAsync, e => !e.Called && Asks(e) is not null);
        foreach (var (name, npc) in script.Steps.SelectMany(s => s.Talks.Keys).Distinct(StringComparer.Ordinal).SelectMany(n => script.Names[n].Select(v => (n, v))))
        {
            uint[] handed = [.. script.Steps.SelectMany(s => s.Hands).Where(h => h.Person == name).Select(h => h.Item).Distinct()];
            if (handed.Length > 0 || goals.Any(g => g.Kind == GoalKind.Bring && Array.IndexOf(g.Npcs, npc) >= 0))
                RegisterNpcGiveEvent(name, npc, (_, item, _) => TalkAsync(name, (Player as PlayerEntity)?.GivingTo ?? 0, item.ItemId), (_, item, _) => Wants(npc, item.ItemId) is not null || Array.IndexOf(handed, item.ItemId) >= 0 && Answers(name));
        }

        foreach (var step in script.Steps)
            foreach (var drop in step.Drops)
                foreach (var monster in drop.Monsters) Drops.Add(new QuestDrop(monster, drop.Item, drop.Percent, drop.Max, () => Falls(step, drop), drop.Tradeable));
        if (script.Places.Length > 0) RegisterPlaces();
        if (goals.Any(g => g.Kind == GoalKind.RaiseSkill)) RegisterEvent(QuestEventKind.SkillUp, _ => RaisedAsync(), _ => Step?.Goals.Exists(g => g.Kind == GoalKind.RaiseSkill) == true);
        if (goals.Any(g => g.Kind == GoalKind.Duel)) RegisterEvent(QuestEventKind.DuelEnd, FoughtAsync, e => e.Other is not null && Step?.Goals.Exists(g => g.Kind == GoalKind.Duel) == true);
        if (goals.Any(g => g.Kind == GoalKind.Buy)) RegisterEvent(QuestEventKind.ShopBuy, BoughtAsync, e => Step?.Goals.Exists(g => g.Kind == GoalKind.Buy && g.Item == e.Id) == true);
        if (goals.Any(g => g.Kind == GoalKind.Wear)) RegisterEvent(QuestEventKind.Equip, _ => SettleAsync(Now), e => Step?.Goals.Exists(g => g.Kind == GoalKind.Wear && Mine(g.Worn) == e.Id) == true);
        if (script.Steps.Any(s => s.PathChosen is not null)) RegisterEvent(QuestEventKind.SkillGroup, _ => EventAsync(Step!.PathChosen!, Now), _ => !_choosing && Step?.PathChosen is not null);
        if (script.Steps.Any(s => s.Broken.Count > 0))
        {
            // a map change is neither getting off nor leaving: he arrives in the saddle. It puts him somewhere else, so 'on placed' hears it
            RegisterEvent(QuestEventKind.Dismount, _ => BrokenAsync("dismount"), _ => !Warps);
            RegisterEvent(QuestEventKind.Placed, _ => BrokenAsync("placed"));
            RegisterEvent(QuestEventKind.Logout, _ => BrokenAsync(Warps ? "placed" : "logout"));
            _stopped = Player is PlayerEntity { ArrivedByWarp: false };
        }

        if (script.Grace is not null || script.Steps.Any(s => s.Done is not null || s.Limit is not null || s.Broken.Count > 0)) RegisterEvent(QuestEventKind.Login, _ => BackAsync()); // the server stopped between the last goal and the step after it
    }

    // ---- hunts, and a quest that comes by itself

    /// <summary>The hunt he is in or, between two, the one that comes next: the first above the last one he was paid for. It allocates nothing</summary>
    private ScriptHunt? Hunt
    {
        get
        {
            var (step, paid) = (Step?.Index ?? -1, State.GetFlag(ScriptHunt.PaidLevel));
            foreach (var hunt in script.Hunts)
            {
                if (step < 0 && hunt.Level > paid) return hunt;
                foreach (var kind in hunt.Kinds) if (kind.Step == step) return hunt;
            }

            return null;
        }
    }

    /// <summary>From which level it is his: the script's, or of the hunt that comes next</summary>
    internal int MinLevel => Hunt?.Level ?? script.MinLevel;

    private protected override int TitleNumber => Hunt?.Level ?? 0;

    /// <summary>He has not begun, or waits for the next time: a round of <c>each time</c> that is over leaves nothing in his quest page</summary>
    private bool Idle => State.Name.Length == 0 || script.EachTime && Resting;

    /// <summary>Also while a quest that comes by itself waits for him to look at it</summary>
    protected override bool HasLetter => !Idle ? base.HasLetter : script.ByItself && Player.Player.Level >= MinLevel && Offered();

    /// <summary>The line that waits for his click, for <c>--play-quest</c></summary>
    internal string? Waiting => Idle && HasLetter ? Title : null;

    // ---- the period of a quest

    private IEventPeriods? _periods;

    /// <summary>The start and the end of a period, as <see cref="Now"/> counts; 0 and 0 when there is none of this name, which the start of the server refuses. It allocates nothing</summary>
    internal (int Start, int End) PeriodOf(string name)
    {
        _periods ??= (Player as PlayerEntity)?.Services.GetService<IEventPeriods>();
        return _periods?.TryGet(name, out var start, out var end) == true ? (Seconds(start), Seconds(end)) : default;
    }

    /// <param name="now">The reading of the event that asks, or null: this moment</param>
    internal bool IsOn(string period, int? now) => PeriodOf(period) is var (start, end) && (now ?? Now) is var at && at >= start && at < end;

    private bool InSeason(int now) => script.During is not { } period || IsOn(period, now);

    /// <summary>He is still in the middle, and the days after the end of the period (<c>and 3 days after</c>) are over too</summary>
    private bool Over(int now) => script.Grace is { } grace && Step is not null && PeriodOf(script.During!).End is not 0 and var end && now >= (long)end + grace;

    /// <summary>As if he had not begun: nothing is taken from his bag, and what was paid to him stays paid</summary>
    private void LeaveSeason()
    {
        if (!State.TryTransition(State.Name, "")) return;
        ArmLimit();
        Player.SendChatInfo(Texts.Quests.SeasonOver.Format(Player.Language, Title));
    }

    private protected override void SecondPassed()
    {
        if (script.Grace is not null && Over(Now)) LeaveSeason();
    }

    /// <summary>One bit for each period that is on: with its beginning and its end the arrow over a person comes and goes</summary>
    private protected override byte ArrowClock
    {
        get
        {
            var on = 0;
            for (var i = 0; i < script.Periods.Length; i++) if (IsOn(script.Periods[i], null)) on |= 1 << i;
            return (byte)on;
        }
    }

    // ---- the time of a step

    /// <summary>The step's time ended with something left to do, or that of the whole quest did. What was done in the time of a step stays done, whenever he comes to say so</summary>
    private bool TooLate(int now) => Over(now) || StepIsOver(now);

    private bool StepIsOver(int now) => Step is { Limit: { } limit } step && State.GetFlag(limit.Flag) is > 0 and var end && now > end && !(step.Counts && AllReached(this, null, step));

    /// <summary>He came in by a login. A step with an <c>on logout</c> that he is still in then was not left as it says: the server stopped, or his warp never ended</summary>
    private bool _stopped;

    /// <summary><c>--play-quest</c> puts him in a state as he plays, not as he comes back: he was never away</summary>
    internal void PlaysOn() => _stopped = false;

    private bool Warps => Player is PlayerEntity { WarpTo: not null };

    internal bool Rides => Player is PlayerEntity { MountVnum: not 0 };

    /// <summary>The bars of his horse in percent, rounded up; 0 and 0 when he has none</summary>
    internal (int Health, int Stamina) HorsePercent
    {
        get
        {
            if (Player is not PlayerEntity { Player.HorseLevel: > 0 and var level } p) return (0, 0);
            var (health, stamina) = p.HorseBars;
            return (Percent(health, HorseRules.MaxHealth(level)), Percent(stamina, HorseRules.Full));

            static int Percent(int points, int full) => (points * 100 + full - 1) / full;
        }
    }

    /// <summary>The talks of a step that he has had since he came in (<see cref="GameEventManager.NpcClickEvent.Step"/>)</summary>
    private HashSet<(ScriptStep, string)>? _heard;

    private Task BrokenAsync(string what) => Step?.Broken.GetValueOrDefault(what) is { } acts ? EventAsync(acts, Now) : Task.CompletedTask;

    private Task BackAsync()
    {
        if (_stopped)
        {
            _stopped = false;
            if (Step?.Broken.ContainsKey("logout") == true) return BrokenAsync("logout"); // it goes to another step, and settles there
        }

        if (Step?.Limit is { } limit && State.GetFlag(limit.Flag) == 0) State.SetFlag(limit.Flag, Now + limit.Seconds); // the step had no limit when he began it
        ArmLimit();
        return SettleAsync(Now);
    }

    /// <summary>The time ends by itself while he plays. It goes on while he is away: at his return, and before anything counts, it is looked at again</summary>
    private void ArmLimit()
    {
        _limit?.Dispose();
        _limit = null;
        if (Step?.Limit is not { } limit || Player is not PlayerEntity p || State.GetFlag(limit.Flag) - Now + 1 is var left && left <= 0) return;
        _limit = After(TimeSpan.FromSeconds(left), () => p.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Login), this)); // as if he came back: what fails there is logged
    }

    // ---- goals

    /// <summary>The goal of the step he is in that this monster still counts for. Asked for every kill: it allocates nothing</summary>
    internal ScriptGoal? Asks(QuestEventArgs e)
    {
        if (Step is not { } step) return null;
        var goals = step.Goals;
        for (var i = 0; i < goals.Count; i++)
            if (goals[i].Kind == GoalKind.Kill && Hunts(goals[i], e) && State.GetFlag(goals[i].Flag!) < goals[i].Count) return goals[i];
        return null;
    }

    private bool Hunts(ScriptGoal goal, QuestEventArgs e) => (goal.Alone ? e.Own : !e.OnlyOwn) && (Rides || !goal.Mounted) && Array.IndexOf(goal.Levels.Length == 0 ? goal.Monsters : goal.Wanted(State.GetFlag("kind"), Player.Player.Level), e.Id) >= 0;

    private Task KilledAsync(QuestEventArgs e)
    {
        var now = Now;
        if (TooLate(now)) return SettleAsync(now);
        var step = Step!;
        List<Act[]>? said = null; // made only where the script says something: any other kill that counts allocates nothing here
        foreach (var goal in step.Goals)
        {
            if (goal.Kind != GoalKind.Kill || !Hunts(goal, e) || State.GetFlag(goal.Flag!) >= goal.Count || goal.Party > 0 && Together(e.Victim) < goal.Party) continue;
            State.AddFlag(goal.Flag!, 1);
            if (step.Counted.TryGetValue(goal.Flag!, out var says)) (said ??= []).Add(says);
        }

        return said is null ? SettleAsync(now) : SayAndSettleAsync(said, now);
    }

    private async Task SayAndSettleAsync(List<Act[]> said, int now)
    {
        foreach (var acts in said) await EventAsync(acts, now); // lines of the chat: nothing in them waits
        await SettleAsync(now);
    }

    /// <summary>How many of his party were near what fell and took part, himself too. The monster tells its kill to every party that hit it enough</summary>
    private int Together(IEntity? victim)
    {
        if (victim is null || Player is not PlayerEntity p) return 0;
        var count = p.NearPartyMembers(victim, _near ??= new PlayerEntity?[PartyData.MaxMembers]);
        Array.Clear(_near); // it keeps nobody who left
        return count;
    }

    // ---- places

    private Dictionary<string, QuestPlace>? _spots; // by their names in the script: the realm's, and of his kingdom, as they were when he came
    private string?[]? _arrows; // the place each arrow of the quest was last sent for

    private void RegisterPlaces()
    {
        if ((Player as PlayerEntity)?.Services.GetService<IOptions<GameOptions>>()?.Value.Quests.Places is not { } realm) return;
        _spots = new(StringComparer.Ordinal);
        foreach (var place in script.Places)
            if (ScriptDefinition.PlaceIn(place, (int)Player.Player.Empire) is { } name && realm.TryGetValue(name, out var found)) _spots[place] = found;
        uint id = 0;
        foreach (var step in script.Steps)
        {
            foreach (var goal in step.Goals)
            {
                for (var i = 0; i < goal.Places.Length; i++)
                {
                    if (_spots.GetValueOrDefault(goal.Places[i]) is not { } at) continue; // the start of the server refuses a script whose place it does not have
                    var which = i;
                    RegisterArrival(++id, at.Map, at.X, at.Y, at.Radius, () => ArrivedAsync(goal, which), () => ReferenceEquals(Step, step) && Lacks(goal, which) && (Rides || !goal.Mounted), notByPush: goal.Mounted);
                }
            }
        }
    }

    internal bool IsOnTheMapOf(string place) => _spots?.GetValueOrDefault(place) is { } at && Player.Map?.Name == at.Map;

    /// <summary>He still has to come to this place, and may do it now</summary>
    private bool Lacks(ScriptGoal goal, int which) => State.GetFlag(goal.Flag!) is var saved && (goal.InOrder ? saved == which : (saved & 1 << which) == 0);

    private Task ArrivedAsync(ScriptGoal goal, int which)
    {
        var now = Now;
        if (TooLate(now)) return SettleAsync(now);
        var says = Step!.Counted.GetValueOrDefault(goal.Flag!);
        State.SetFlag(goal.Flag!, State.GetFlag(goal.Flag!) is var saved && goal.InOrder ? saved + 1 : saved | 1 << which);
        return says is null ? SettleAsync(now) : SayAndSettleAsync([says], now);
    }

    /// <summary>An arrow on each place he may go to now; of places in order, on the next one. What is shown right already is not sent again</summary>
    private protected override void SendPlaceArrows(IMap map)
    {
        if (_spots is null) return;
        _arrows ??= new string?[ScriptCompiler.MaxPlaces];
        var slot = 0;
        if (Step is { } step)
        {
            foreach (var goal in step.Goals)
            {
                for (var i = 0; i < goal.Places.Length; i++)
                {
                    var place = goal.Places[i];
                    if (!Lacks(goal, i) || _spots.GetValueOrDefault(place) is not { } at || at.Map != map.Name) HideArrow(++slot);
                    else if (!Shows(++slot) || _arrows[slot - 1] != place)
                    {
                        _arrows[slot - 1] = place;
                        ShowArrow(slot, Say(goal.TextKey), at.X, at.Y);
                    }
                }
            }
        }

        while (slot < ScriptCompiler.MaxPlaces) HideArrow(++slot);
    }

    /// <summary>A duel that ended in a death counts, whoever won</summary>
    private Task FoughtAsync(QuestEventArgs e)
    {
        var now = Now;
        if (TooLate(now)) return SettleAsync(now);
        foreach (var goal in Step!.Goals)
            if (goal.Kind == GoalKind.Duel && e.Other!.Player.Level >= goal.OtherLevel && (!goal.OtherAccount || e.Other.Player.AccountId != Player.Player.AccountId)) State.SetFlag(goal.Flag!, 1);
        return SettleAsync(now);
    }

    /// <summary>The goal of the step he is in that this person still takes the item for</summary>
    private ScriptGoal? Wants(uint npc, uint item)
    {
        foreach (var goal in Step?.Goals ?? [])
            if (goal.Kind == GoalKind.Bring && Array.IndexOf(goal.Npcs, npc) >= 0 && goal.Item == item && State.GetFlag(goal.Flag!) < goal.Count) return goal;
        return null;
    }

    /// <summary>A quest drop falls in its step, until what it is brought for is there. Asked for every kill: it allocates nothing</summary>
    private bool Falls(ScriptStep step, DropDef drop)
    {
        if (!ReferenceEquals(Step, step) || drop.During is { } period && !IsOn(period, null)) return false;
        var (asked, item) = (false, drop.Item);
        foreach (var goal in step.Goals)
        {
            if (goal.Kind is not (GoalKind.Bring or GoalKind.Hand) || goal.Item != item) continue;
            if (!IsReached(this, null, goal)) return true;
            asked = true;
        }

        return !asked;
    }

    protected override bool CountsWhatIsCarried => Step is { } step && step.Goals.Exists(g => g.Kind == GoalKind.Bring);

    private long _notes; // what the notes last showed

    /// <summary>A note comes, goes and counts down with the clock: the panel is built again only when one of them says something else</summary>
    private protected override bool PanelMoved()
    {
        if (script.ByItself && Idle) return HasLetter != LetterShown; // his level, another quest, its period or the hour lets it begin now
        if (Step is not { Notes.Count: > 0 } step) return false;
        long shows = State.Changes;
        foreach (var note in step.Notes)
            shows = shows * 1_000_003 + (note.When(this, null) == 0 ? -1 : note.Text.Args is not [var arg] ? 0 : arg.Until is { } moment ? Minutes(AboutSeconds((long)moment(this, null) - Now)) : arg.Number?.Invoke(this, null) ?? 0);
        if (shows == _notes) return false;
        _notes = shows;
        return true;
    }

    private Task RaisedAsync()
    {
        var now = Now;
        if (TooLate(now)) return SettleAsync(now);
        foreach (var goal in Step!.Goals) if (goal.Kind == GoalKind.RaiseSkill) State.SetFlag(goal.Flag!, 1);
        return SettleAsync(now);
    }

    private Task BoughtAsync(QuestEventArgs e)
    {
        var now = Now;
        if (TooLate(now)) return SettleAsync(now);
        foreach (var goal in Step!.Goals)
            if (goal.Kind == GoalKind.Buy && goal.Item == e.Id) State.SetFlag(goal.Flag!, (int)Math.Min(goal.Count, State.GetFlag(goal.Flag!) + e.Count));
        return SettleAsync(now);
    }

    internal static bool IsReached(ScriptQuest quest, ScriptRun? run, ScriptGoal goal) => goal.Kind == GoalKind.Talk || DoneOf(quest, run, goal) >= goal.Count;

    /// <summary>How much of the goal is done: what is saved, or changed in this event, for it</summary>
    internal static int DoneOf(ScriptQuest quest, ScriptRun? run, ScriptGoal goal) => goal.Done(run?.Get(goal.Flag!) ?? quest.State.GetFlag(goal.Flag!));

    internal static bool AllReached(ScriptQuest quest, ScriptRun? run, ScriptStep step)
    {
        foreach (var goal in step.Goals) if (!IsReached(quest, run, goal)) return false;
        return true;
    }

    /// <summary>A point that was in a skill of his path, or what he wore, before the step began counts</summary>
    private void SeeWhatIsThere()
    {
        foreach (var goal in Step?.Goals ?? [])
            if (goal.Kind is GoalKind.RaiseSkill or GoalKind.Wear && State.GetFlag(goal.Flag!) == 0 && (goal.Kind == GoalKind.Wear ? Wears(Mine(goal.Worn)) : HasPathPoint())) State.SetFlag(goal.Flag!, 1);
    }

    /// <summary>Takes him out when the time of the whole quest ended, runs what the step's <c>limit</c> says when its own did, or <c>on done</c> when its goals are reached</summary>
    private Task SettleAsync(int now, int entered = 0)
    {
        if (Over(now))
        {
            LeaveSeason();
            return Task.CompletedTask;
        }

        if (StepIsOver(now)) return entered < ScriptCompiler.MaxEntered ? EventAsync(Step!.Limit!.Then, now, entered) : Task.CompletedTask;
        SeeWhatIsThere();
        return Step is { Done: { } done, Counts: true } step && AllReached(this, null, step) && entered < ScriptCompiler.MaxEntered ? EventAsync(done, now, entered) : Task.CompletedTask;
    }

    // ---- what the client shows

    protected override IReadOnlyList<QuestStep>? Steps
    {
        get
        {
            if (Step is not { } step) return null;
            var shown = new List<QuestStep>(step.Goals.Count + 1);
            foreach (var goal in step.Goals)
            {
                var kind = goal.Kind switch { GoalKind.Kill => QuestStepKind.Monster, GoalKind.Talk => QuestStepKind.Person, GoalKind.Duel => QuestStepKind.Duel, GoalKind.Arrive => QuestStepKind.Place, GoalKind.RaiseSkill or GoalKind.Bring or GoalKind.Hand or GoalKind.Buy or GoalKind.Wear => QuestStepKind.Item, _ => QuestStepKind.None };
                shown.Add(new QuestStep(kind, goal.TextKey, goal.Flag is null ? 0 : Math.Min(goal.Count, DoneOf(this, null, goal) + (goal.Kind == GoalKind.Bring ? Carried(goal.Item) : 0)), goal.Count));
            }

            foreach (var note in step.Notes)
                if (note.When(this, null) != 0) shown.Add(new QuestStep(QuestStepKind.None, note.Text.Key, 0, 1, note.Text.Args is not [var arg] ? null : arg.Until is { } moment ? About((long)moment(this, null) - Now) : ArgsOf(note.Text, null, Player.Language)[0]));
            if (step.BackKey is { } back && AllReached(this, null, step)) shown.Add(new QuestStep(QuestStepKind.Person, back, 0, 1));
            return shown;
        }
    }

    /// <summary>The panel as the player reads it, a line for each thing the step asks for</summary>
    internal IEnumerable<string> Panel() =>
        from s in Steps ?? [] select (s.Arg is null ? Say(s.Key) : Say(s.Key, s.Arg)) + (s.Total > 1 ? $" {s.Done}/{s.Total}" : s.Done > 0 ? " (done)" : "");

    private protected override IReadOnlyList<string> ArrowReads => script.Reads;

    protected override uint? ArrowNpc
    {
        get
        {
            if (Idle) return !script.Repeats && script.From.Length > 0 && Player.Player.Level >= script.MinLevel && Offered() ? Here(script.From) : null;
            if (Step is not { } step) return null;
            foreach (var goal in step.Goals)
            {
                if (goal.Kind == GoalKind.Talk) return Here(goal.Npcs);
                // a point needs a path: without one, whoever talks in this step is the way to it
                if (goal.Kind == GoalKind.RaiseSkill && Player.Player.SkillGroup == 0 && step.Talks.Count > 0) return Here(step.Talks.Keys.First());
            }

            return step.BackKey is not null && AllReached(this, null, step) ? Here(step.BackName!) : null;
        }
    }

    private uint Here(string person) => Here(script.Names[person]);

    /// <summary>Of a person with several numbers (another one in each kingdom), the one who stands on the player's map</summary>
    private uint Here(uint[] npcs)
    {
        if (npcs.Length > 1 && (Player as PlayerEntity)?.Map is World.Map map)
            foreach (var npc in npcs) if (map.PersonOf(npc) is not null) return npc;
        return npcs[0];
    }

    // ---- what a condition asks

    internal bool IsDone(string quest) => QuestDone(quest);

    /// <summary>The class as the place it has in the lists of a script (<see cref="ScriptCompiler.ClassNames"/>, in the order of the classes)</summary>
    internal int ClassIndex => (int)Player.Player.PlayerClass.GetClass();

    /// <summary>The first skill of his class in the path of <paramref name="group"/></summary>
    internal int? FirstSkill(ESkillGroup group) =>
        ClassRules.Of(Player.Player.PlayerClass.GetClass()).FirstSkill + (group == ESkillGroup.BRANCH_A ? 0 : 15);

    /// <summary>Of an item that is another one for each class and path, the player's (<see cref="ScriptArg.Item"/>)</summary>
    internal uint Mine(uint[] each) => each.Length == 1 ? each[0]
        : each[ClassIndex * ScriptCompiler.PathNames.Length + (Player.Player.SkillGroup is var path and (ESkillGroup.BRANCH_A or ESkillGroup.BRANCH_B) ? (int)path : 0)];

    private static readonly EquipmentSlot[] Slots = Enum.GetValues<EquipmentSlot>();

    private bool Wears(uint item)
    {
        foreach (var slot in Slots) if (Player.Inventory.EquipmentWindow.GetItem(slot)?.ItemId == item) return true;
        return false;
    }

    /// <summary>How many he has, in the bag or on him. What is held for something else (an open trade, his own shop, the sash window) or is past its time is not his to show</summary>
    internal int Has(uint[] items)
    {
        var item = Mine(items);
        return FreeCount(item) + (Wears(item) ? 1 : 0);
    }

    // plain loops: asked for each line of a talk
    private bool IsFree(ItemInstance i, uint item) => i.ItemId == item && !i.IsKey && (Player is not PlayerEntity p || !p.IsHeld(i));

    private int FreeCount(uint item)
    {
        var (items, count) = (Player.Inventory.Items, 0);
        for (var i = 0; i < items.Count; i++) if (IsFree(items[i], item)) count += items[i].Count;
        return count;
    }

    private ItemInstance? FreeStack(uint item)
    {
        var items = Player.Inventory.Items;
        for (var i = 0; i < items.Count; i++) if (IsFree(items[i], item)) return items[i];
        return null;
    }

    /// <summary>A skill of the path of the player has at least one point (the six skills of his class and group)</summary>
    internal bool HasPathPoint()
    {
        var group = (byte)Player.Player.SkillGroup;
        if (group is not (1 or 2)) return false;
        if (FirstSkill(Player.Player.SkillGroup) is not { } first) return false;
        for (var id = first; id < first + 6; id++) if (Player.Skills[(ESkill)id] is { Level: > 0 }) return true;
        return false;
    }

    // ---- the talk

    /// <summary>Between the rounds of a <c>daily</c> quest or of one that is <c>each time</c>. One saved as <c>done</c> before the quest was daily is read the same way (<see cref="TalkAsync"/>)</summary>
    private bool Resting => script.Rounds && State.Name is "rest" or "done";

    /// <summary>His last round was of another day or, with <c>each time</c>, he accepted it before the period that is on now began</summary>
    private bool RoundIsOpen(int now) => script.EachTime ? InSeason(now) && AcceptedBefore() : OpenAgain("day");

    private bool AcceptedBefore() => State.GetFlag(ScriptDefinition.RoundAt) < PeriodOf(script.During!).Start;

    /// <summary>Whether the person has something to say to this player now: he offers the quest, or the step has an <c>on talk</c> with him</summary>
    private bool Answers(string name)
    {
        if (State.Name.Length != 0 && !Resting) return Step?.Talks.ContainsKey(name) == true;
        // under the level he says so (otherwise) or, with nothing to say, stays silent and lets the others answer
        return name == script.From && Now is var now && (NotNow(now) is not null || Offered(now) && (Player.Player.Level >= script.MinLevel || script.TooLow is not null));
    }

    /// <summary>What he reads who cannot begin now and could at another time: until the next round, and outside the period</summary>
    private ScriptText? NotNow(int now)
    {
        var on = InSeason(now);
        if (Resting && (on || script.EachTime) && !RoundIsOpen(now) && script.Rest is { } rest) return rest;
        return on || script.Away is null || !Suits() ? null : script.Away;
    }

    /// <summary>Everything the start asks but the lowest level</summary>
    private bool Offered(int now) => InSeason(now) && (State.Name.Length == 0 || Resting && RoundIsOpen(now)) && Suits();

    private bool Offered() => Offered(Now);

    /// <summary>What the start asks of him, without the time and the lowest level</summary>
    private bool Suits() =>
        AfterIsDone() && (script.MaxLevel == 0 || Player.Player.Level <= script.MaxLevel) &&
        (script.Classes.Length == 0 || script.Classes.Contains(ScriptCompiler.ClassNames[ClassIndex])) &&
        (script.Kingdoms.Length == 0 || (int)Player.Player.Empire is var k and >= 1 and <= 3 && script.Kingdoms.Contains(ScriptCompiler.KingdomNames[k - 1])) &&
        (script.When is null || script.When(this, null) != 0);

    private bool AfterIsDone()
    {
        foreach (var quest in script.After) if (!QuestDone(quest)) return false;
        return true;
    }

    /// <param name="dragged">
    /// The item he dragged onto the person, or 0: then the person asks for everything that is brought to him. An <c>on hand</c> for it is what happens; else he asks, and takes
    /// what the goal still lacks on a yes. The client drags a stack with a count of 1, whatever is in it, so the count of the packet says nothing
    /// </param>
    private async Task TalkAsync(string person, uint vid, uint dragged = 0)
    {
        TalkingTo = vid;
        if (script.Rounds && State.Name == "done") State.TryTransition("done", "rest", ("day", (Player as PlayerEntity)?.QuestDay ?? 0)); // open again tomorrow
        var now = Now;
        if (State.Name.Length != 0) await SettleAsync(now); // what he did before the step began, or while the server stopped
        var run = new ScriptRun(this, person, now) { Offers = State.Name.Length == 0 || Resting };
        if (run.Offers && NotNow(now) is { } later) await SayAsync(run, later);
        else if (run.Offers && !InSeason(now)) Text(Say(Texts.Quests.NoLongerOffered)); // it ended while he chose among several quests, or he was taken out of it just now
        else if (run.Offers) await OfferAsync(run);
        else if (dragged != 0 && Step?.HandOf(person, dragged) is { } handed) await RunAsync(run, handed);
        else if (Step is { } step && step.Talks.GetValueOrDefault(person) is { } acts && await AskForWhatHeBringsAsync(run, dragged))
        {
            (_heard ??= []).Add((step, person));
            await RunAsync(run, acts);
        }
        Show(run, more: false);
        Done();
        if (State.Name == run.At) await SettleAsync(run.Now, run.Entered);
    }

    /// <summary>
    /// He carries what a goal brings to this person: the person asks before he takes any of it, and each stack goes with its count in one unit
    /// (<see cref="Quest.TakeInAsync"/>). A no, or a window that was closed, takes nothing and the talk goes on. False: the talk ends here
    /// </summary>
    private async Task<bool> AskForWhatHeBringsAsync(ScriptRun run, uint dragged)
    {
        if (Step is not { } step || (Player as PlayerEntity)?.Map?.GetEntity(TalkingTo) is not { } person) return true;
        var brought = new List<(ScriptGoal Goal, int Count)>();
        foreach (var goal in step.Goals)
        {
            if (goal.Kind != GoalKind.Bring || dragged != 0 && goal.Item != dragged || Array.IndexOf(goal.Npcs, person.EntityClass) < 0) continue;
            var left = FreeCount(goal.Item);
            foreach (var earlier in brought) if (earlier.Goal.Item == goal.Item) left -= earlier.Count; // two goals may want the same item
            if (Math.Min(left, goal.Count - State.GetFlag(goal.Flag!)) is var count and > 0) brought.Add((goal, count));
        }

        if (brought.Count == 0) return true;
        Text(Say(Texts.Quests.HandOverAsk));
        foreach (var (goal, count) in brought) Text(Texts.Quests.HandOverLine.Format(Player.Language, NameOf(MarkKind.Item, goal.Item), count));
        var answer = await ChoiceAsync(false, Say(Texts.Quests.HandOverYes), Say(Texts.Quests.NotNow));
        run.Answered();
        if (answer != 0) return true;
        foreach (var (goal, count) in brought)
        {
            // looked at again before each stack: the answer and each write took time. Never more than he read
            for (var taken = 0; Math.Min(count - taken, goal.Count - State.GetFlag(goal.Flag!)) is var left and > 0;)
            {
                if (StillThere(run) && FreeStack(goal.Item) is { } stack && Math.Min(stack.Count, left) is var take && await TakeInAsync(goal.Flag!, stack, take))
                {
                    taken += take;
                    continue;
                }

                await BusyAsync(run);
                return false;
            }
        }

        return true;
    }

    // ---- the use of an item

    /// <summary>What the script says of the use of this item, if anything</summary>
    internal ScriptUse? UseOf(uint item)
    {
        foreach (var use in script.Uses) if (use.Item == item) return use;
        return null;
    }

    /// <summary>What the script does when he uses this stack (<c>on use</c>). The dialog waits for his answers, so nobody waits for the task</summary>
    internal async Task UseAsync(ItemInstance item)
    {
        if (Player.CurrentQuest is not null || UseOf(item.ItemId) is not { } use) return;
        var run = new ScriptRun(this, "", Now) { Used = item, Offers = use.Begins };
        try
        {
            if (use.Begins) await BeginAsync(run);
            else await DoAsync(run, use.Acts);
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            Done(silent: true); // the client's dialog closes; the refusal itself is logged by who started this
            throw;
        }

        var silent = run.Page.Count == 0 && !(use.Begins && run.Pages > 0); // after an offer the window closes as after a talk
        Show(run, more: false);
        Done(silent);
        if (run.Drew && Step is { Hunted: { Length: > 0 } asked } && State.Name == run.At)
            Player.SendChatInfo(Texts.Quests.HuntBegun.Format(Player.Language, string.Join(Player.Language == Language.Pt ? " e " : " and ", asked.Select(a => Read(a, run)))));
        if (use.Begins && State.Name == run.At) await SettleAsync(run.Now, run.Entered); // what the step asks for may be there already
    }

    /// <summary>The item he used begins the quest: at once, or after the offer. Whoever may not begin reads why, and keeps the item</summary>
    private async Task BeginAsync(ScriptRun run)
    {
        if (State.Name.Length != 0 && !Resting) Player.SendChatInfo(Say(script.Books.Length > 0 ? Texts.Quests.OneHunt : Texts.Quests.AlreadyBegun));
        else if (NotNow(run.Now) is { } later) await SayAsync(run, later);
        else if (!Offered(run.Now) || Player.Player.Level < MinLevel && script.TooLow is null) Player.SendChatInfo(Say(Texts.Quests.NotForYou));
        else if (script.Offer.Length > 0 || Player.Player.Level < MinLevel) await OfferAsync(run);
        else if (!StillThere(run)) await BusyAsync(run);
        else await RunAsync(run, First(run, 0));
    }

    /// <summary>What accepting does: into the step, and with an item that begins the quest the item goes in the same write</summary>
    private Act[] First(ScriptRun run, int step)
    {
        if (run.Used is not { } used) return script.Accepted ?? [new GoAct(0, step, false)];
        SetAct[] sets = [];
        if (Player is PlayerEntity p && Array.Find(script.Books, b => b.Item == used.ItemId) is { } book)
        {
            // the hunt, and the number that its prize is worked out of: both saved in the write that takes the item, so nothing is drawn again later
            step = book.Steps[p.RollInclusive(1, book.Steps.Length) - 1];
            sets = [new SetAct(0, ScriptPick.Roll, p.RollInclusive(1, ScriptPick.MaxRoll), false, 0, ScriptPick.MaxRoll)];
            run.Drew = true;
        }

        return [new PayAct(0, null, new RewardDef(0, 0, [], 0), sets, step, null) { Together = true, Takes = [([used.ItemId], 1)] }];
    }

    /// <summary>
    /// The click on a hunt that an item gave: how far he is, and whether he gives it up, asked twice because the item is lost. A prize that waits for room is tried first. Closing the window goes on with the hunt
    /// </summary>
    private async Task GiveUpAsync(ScriptStep step)
    {
        var (at, waits) = (State.Name, AllReached(this, null, step));
        if (waits)
        {
            await SettleAsync(Now);
            if (State.Name != at) return; // paid
        }

        foreach (var line in Panel()) Text(line);
        if (waits) Text(Say(Texts.Quests.PrizeStillWaits));
        if (await ChoiceAsync(false, Say(Texts.Quests.GiveUp), Say(Texts.Quests.GoOn)) == 0)
        {
            Text(Say(Texts.Quests.GiveUpSure));
            if (waits) Text(Say(Texts.Quests.GiveUpPrize));
            if (await ChoiceAsync(false, Say(Texts.Quests.GiveUp), Say(Texts.Quests.GoOn)) == 0)
            {
                // the hunt may have ended while he read: what is paid now, or waits without his having read it, is not given up
                if (State.Name == at && Player is PlayerEntity { RewardPending: false } && AllReached(this, null, step) == waits &&
                    State.TryTransition(at, "", [(ScriptPick.Roll, 0), .. ScriptBook.Counts.Select(c => (c, 0))])) Text(Say(Texts.Quests.GaveUp));
                else Text(Say(Texts.Quests.NoLongerOffered));
            }
        }

        Done();
    }

    internal int Alignment => Player is PlayerEntity p ? GrandMasterTraining.AlignmentOf(p) : 0;

    internal bool TrainingReady => Player is PlayerEntity p && GrandMasterTraining.Ready(p);

    /// <summary>The grade of the chosen skill as it is now; 0 when none was chosen</summary>
    internal int GradeOf(ScriptRun? run) => run?.Skill is { } chosen && Player.Skills[chosen.Skill] is { } skill ? GrandMasterTraining.GradeOf(skill.Level) : 0;

    /// <summary>The skills he can train, and a way out that is always the last. A no ends the event</summary>
    private async Task<Flow> ChooseSkillAsync(ScriptRun run, ChooseSkillAct choose)
    {
        var skills = Player is PlayerEntity { Skills: PlayerSkills known } ? known.GrandMasterSkills() : [];
        if (skills.Count == 0)
        {
            if (choose.Otherwise is { } none) await DoAsync(run, none);
            return Flow.End;
        }

        if (!await SayAsync(run, choose.Question))
        {
            await BusyAsync(run);
            return Flow.End;
        }

        Show(run, more: false);
        var answer = await ChoiceAsync(false, [.. skills.Select(GrandMasterTraining.NameOf), Say(Texts.Quests.Cancel)]);
        run.Answered();
        if (answer >= skills.Count) return Flow.End;
        if (!StillThere(run) || Player.Skills[skills[answer]] is null)
        {
            await BusyAsync(run);
            return Flow.End;
        }

        run.Skill = GrandMasterTraining.Choose((PlayerEntity)Player, skills[answer]);
        return Flow.On;
    }

    /// <summary>The word that the last box asked for (<c>--play-quest --all-ways</c>)</summary>
    internal string? WordAsked { get; private set; }

    private async Task<Flow> InputAsync(ScriptRun run, InputAct input)
    {
        if (!Save(run)) return Flow.End;
        Show(run, more: false);
        WordAsked = input.Word;
        var typed = await InputAsync();
        run.Answered();
        if (!input.Is(typed))
        {
            if (input.Otherwise is { } otherwise) await DoAsync(run, otherwise);
            return Flow.End;
        }

        if (StillThere(run)) return Flow.On;
        await BusyAsync(run);
        return Flow.End;
    }

    /// <summary>The engine's training of a grand master skill (<see cref="GrandMasterTraining"/>): once for each use, with the stack he used</summary>
    private async Task<Flow> TrainSkillAsync(ScriptRun run, TrainSkillAct train)
    {
        if (run is { Skill: { } chosen, Used: { } stone, Trained: null } && Player is PlayerEntity p && StillThere(run)) run.Trained = await GrandMasterTraining.TrainAsync(p, stone, chosen);
        else run.Trained = null;
        if (run.Trained is not null) return Flow.On;
        if (train.Otherwise is { } otherwise) await DoAsync(run, otherwise);
        else await BusyAsync(run);
        return Flow.End;
    }

    private async Task OfferAsync(ScriptRun run)
    {
        if (Player.Player.Level < MinLevel)
        {
            if (script.TooLow is { } low) await SayAsync(run, low);
            return;
        }

        run.Shows = QuestPageState.Offered;
        if (await DoAsync(run, script.Offer) == Flow.End)
        {
            run.Shows = QuestPageState.Running; // nothing is offered now: a page without the prize
            return;
        }

        Show(run, more: false);
        var (hunt, refuse) = (Hunt, script.Refuse is { } no ? Read(no, run) : Say(Texts.Quests.NotNow));
        var answer = hunt is null ? await ChoiceAsync(false, script.Accept is { } yes ? Read(yes, run) : Say(Texts.Quests.Accept), refuse)
            : await ChoiceAsync(false, [.. hunt.Kinds.Select(k => Read(k.Answer, run)), refuse]);
        run.Shows = QuestPageState.Running;
        run.Answered();
        if (answer >= (hunt?.Kinds.Length ?? 1))
        {
            if (script.Refused is { } refused) await SayAsync(run, refused);
            else Text(Say(Texts.Quests.Declined));
        }
        else if (!Offered(run.Now) || Player.Player.Level < MinLevel) // what the offer asked is asked again: the reading took time
        {
            if (Player.Player.Level < MinLevel && script.TooLow is { } low) await SayAsync(run, low);
            else Text(Say(Texts.Quests.NoLongerOffered));
        }
        else if (!StillThere(run)) await BusyAsync(run);
        else await RunAsync(run, First(run, hunt?.Kinds[answer].Step ?? 0));
    }

    /// <summary>An event with nobody talking to the player: its lines go to the chat</summary>
    private Task EventAsync(Act[] acts, int now, int entered = 0) => RunAsync(new ScriptRun(this, null, now) { Entered = entered }, acts, settles: true);

    /// <summary>Runs an event to its end: what it does, the step it goes to and, when it goes on talking, what the same person says there</summary>
    private async Task RunAsync(ScriptRun run, Act[] acts, bool settles = false)
    {
        while (true)
        {
            await DoAsync(run, acts);
            var (goes, talking) = (run.Goes, run.GoesTalking);
            run.Goes = -1;
            if (!Save(run, run.Moved ? -1 : goes)) return; // a payment has moved him already
            run.Moved = false;
            if (goes < 0) return;
            run.Entered++;
            if (talking && run.Person is { } person && script.Steps[goes].Talks.TryGetValue(person, out var next) && run.Entered <= ScriptCompiler.MaxEntered)
            {
                acts = next;
                continue;
            }

            if (settles) await SettleAsync(run.Now, run.Entered); // a talk settles when its page was sent
            return;
        }
    }

    /// <summary>What the event changed, and the step (or the beginning) it goes to with its goals at 0, as one change of the saved state. False: the player is not in the step any more</summary>
    private bool Save(ScriptRun run, int goes = -1)
    {
        if (State.Name != run.At) return false;
        if (goes >= 0)
        {
            ClearGoals(run, goes);
            if (run.At is "" or "rest") BeginRound(run);
        }

        var back = goes == GoAct.Beginning;
        if (goes < 0 && !back && run.Pending.Count == 0) return true;
        var to = back ? "" : goes < 0 ? run.At : script.Steps[goes].Name;
        if (!State.TryTransition(run.At, to, Flags(run))) return false;
        run.Pending.Clear();
        run.At = to;
        if (goes >= 0 || back) ArmLimit();
        return true;
    }

    /// <summary>With the first step of a round, in the one change that goes there: the monsters his level chooses are kept for the whole of it, and a new day or period pays again what the last one paid on the way</summary>
    private void BeginRound(ScriptRun run)
    {
        foreach (var step in script.Steps)
            foreach (var goal in step.Goals)
                if (goal.Levels.Length > 0) run.Pending["kind"] = (int)goal.Wanted(0, Player.Player.Level)[0];
        // who gave up and accepts again in one period was paid already, so there only the moment tells an old round
        if (script.EachTime ? AcceptedBefore() : run.At == "rest") foreach (var pay in script.Pays) if (pay.Mark is { } mark) run.Pending[mark] = 0;
        if (script.EachTime) run.Pending[ScriptDefinition.RoundAt] = run.Now;
    }

    private void ClearGoals(ScriptRun run, int step)
    {
        foreach (var goal in script.Steps[step].Goals) if (goal.Flag is { } flag) run.Pending[flag] = 0;
        if (script.Steps[step].Limit is { } limit) run.Pending[limit.Flag] = run.Now + limit.Seconds;
    }

    private static (string, int)[] Flags(ScriptRun run) => [.. run.Pending.Select(p => (p.Key, p.Value))];

    /// <summary>
    /// What an answer took time to change, looked at again before anything else happens: he is alive and not on his way out, near the person, in the same step.
    /// At the end of the quest only words are left, and they need nothing
    /// </summary>
    private bool StillThere(ScriptRun run) => run.Used is { } used ? Player is PlayerEntity { CanReceiveReward: true } user && GrandMasterTraining.Usable(user, used) :
        State.Name == run.At && !Shut(run) && !Over(run.Now) && (run.Shows == QuestPageState.Ready || Player is PlayerEntity { CanReceiveReward: true } p && (run.Person is "" || p.Map?.GetEntity(TalkingTo) is { } npc && p.IsNear(npc)));

    /// <summary>He has not begun yet and the period ended while he read or chose</summary>
    private bool Shut(ScriptRun run) => run is { Offers: true, At: "" or "rest", Shows: not QuestPageState.Ready } && !InSeason(run.Now);

    private async Task BusyAsync(ScriptRun run)
    {
        if (Shut(run)) Text(Say(Texts.Quests.NoLongerOffered));
        else if (script.Busy is { } busy) await SayAsync(run, busy);
        else Tell(run, Files?.Find(QuestTexts.Realm, "busy") ?? Texts.Quests.Busy);
    }

    /// <summary>A line of the server's own, where the script has none</summary>
    private void Tell(ScriptRun run, Text text)
    {
        if (run.Person is null) Player.SendChatInfo(Say(text));
        else Text(Say(text));
    }

    // ---- lines and pages

    private object?[] ArgsOf(ScriptText text, ScriptRun? run, Language language)
    {
        if (text.Args.Length == 0) return [];
        var args = new object?[text.Args.Length];
        for (var i = 0; i < args.Length; i++)
        {
            args[i] = text.Args[i] switch
            {
                { Number: { } number, Words: { } words } => number(this, run) == 1 ? words.One : words.Many,
                { Number: { } number } => number(this, run),
                { Item: { } each } => NameOf(MarkKind.Item, Mine(each)),
                { Skill: true } => run?.Skill is { } chosen ? GrandMasterTraining.NameOf(chosen.Skill) : "",
                { Until: { } moment } => Lasting((long)moment(this, run) - (run?.Now ?? Now)),
                { Levels: { } levels } => Hunted(levels, run, language),
                var a => ReadIn(language, a.Text!, run),
            };
        }

        return args;
    }

    /// <summary>The monsters of this round; before it begins, the ones his level would choose now</summary>
    private string Hunted(ScriptLevel[] levels, ScriptRun? run, Language language)
    {
        var begun = run?.Shows == QuestPageState.Ready || State.Name.Length > 0 && !Resting;
        var entry = ScriptLevel.Of(levels, begun ? State.GetFlag("kind") : 0, Player.Player.Level);
        if (entry.Words is { } words) return ReadIn(language, words, run);
        var names = entry.Monsters.Select(m => NameOf(MarkKind.Monster, m)).ToArray();
        return names.Length == 1 ? names[0] : $"{string.Join(", ", names[..^1])} {(language == Language.Pt ? "ou" : "or")} {names[^1]}";
    }

    private string NameOf(MarkKind kind, uint number) => Files?.Names?.NameOf(kind, number.ToString(System.Globalization.CultureInfo.InvariantCulture)) ?? "";

    /// <summary>The text of his class or of his kingdom, where there is one for each</summary>
    private ScriptText Own(ScriptText text) => text.ByClass is { } each ? Own(each[ClassIndex]) : text.ByKingdom is { } kingdoms ? Own(kingdoms[(int)Player.Player.Empire is var k and >= 1 and <= 3 ? k : 0]) : text;

    internal string Read(ScriptText text, ScriptRun? run) => ReadIn(Player.Language, text, run);

    private string ReadIn(Language language, ScriptText text, ScriptRun? run, int? most = null)
    {
        text = Own(text);
        return SayIn(language, text.Key, ArgsOf(text, run, language), most);
    }

    /// <summary>One text, over as many lines and pages as it takes. False: a page was full, and when the player had read it he was not there any more (<see cref="StillThere"/>)</summary>
    private async ValueTask<bool> SayAsync(ScriptRun run, ScriptText text)
    {
        text = Own(text);
        foreach (var line in Wrapped(text.Key, ArgsOf(text, run, Player.Language)))
        {
            if (run.Person is null)
            {
                Player.SendChatInfo(Plain(line));
                continue;
            }

            if (run.Page.Count == LinesOfAPage && !await NextPageAsync(run)) return false;
            run.Page.Add(line);
        }

        return true;
    }

    /// <summary>
    /// The letter of the step: one page (its room is <see cref="QuestTexts.LetterMax"/>). Of a quest that comes by itself it is the offer. With all done and nobody to go
    /// back to, it is what he does about a prize that did not fit his bag
    /// </summary>
    protected override Task LetterAsync()
    {
        if (Idle) return OfferItselfAsync();
        if (Step is { Hunted.Length: > 0 } hunt) return GiveUpAsync(hunt);
        if (Step is { Done: not null, Counts: true } step && AllReached(this, null, step)) return SettleAsync(Now);
        var key = $"letter.{State.Name}";
        if (Hunt is not null) foreach (var line in Panel()) Text(line); // it has no letter of its own: how far he is
        else if (Files?.Find(State.QuestId, key) is null) return Task.CompletedTask;
        else foreach (var line in Wrapped(key, [])) Text(Plain(line));
        Done();
        return Task.CompletedTask;
    }

    private async Task OfferItselfAsync()
    {
        TalkingTo = 0;
        var run = new ScriptRun(this, "", Now) { Offers = true };
        await OfferAsync(run);
        Show(run, more: false);
        Done();
        if (State.Name == run.At) await SettleAsync(run.Now, run.Entered); // what the step asks for may be there already
    }

    /// <summary>What an offer shows that the quest pays: only when there is one answer to that, and never what a <c>pick</c> drew</summary>
    internal QuestReward? PrizeTold => PayTold is { } pay ? RewardOf(pay) : null;

    private PayAct? PayTold => Hunt is { } hunt ? hunt.Pay : script.Pays.Where(p => p.Finishes && p.GivesBack is null).ToArray() is [{ Pick: null } one] ? one : null;

    /// <summary>The window's prizes have no place for a bonus for a time, so each is a line of the text, and one in the chat when it is paid</summary>
    private IEnumerable<string> BoostLines(PayAct pay) => pay.Boosts.Select(BoostLine);

    private string BoostLine(ScriptBoost b) => Texts.Quests.Boost.Format(Player.Language, Texts.Quests.BonusNames[b.Bonus.Name].Format(Player.Language), b.Bonus.Value, b.Length);

    /// <summary>The lines written so far go to the page that is about to be sent, and to the window of a client that has one</summary>
    private void Show(ScriptRun run, bool more)
    {
        if (run.Page.Count == 0) return;
        if (!more && run.Shows == QuestPageState.Offered && PayTold is { } told)
            run.Page.AddRange(BoostLines(told).SelectMany(line => QuestMarks.Wrap([new MarkPiece(PieceKind.Text, line)], new QuestNames(this, Files?.Names), QuestTexts.LineMax)));
        run.Pages++;
        ShowPage(run.Shows, run.Pages, run.Pages + (more ? 1 : 0), [.. run.Page], run.Shows == QuestPageState.Running ? null : PrizeTold, MinLevel);
        foreach (var line in run.Page) Text(Plain(line));
        run.Page.Clear();
    }

    /// <summary>Sends the page and waits for him to read it. False: he is not there any more</summary>
    private async Task<bool> NextPageAsync(ScriptRun run)
    {
        if (run.Page.Count == 0) return true;
        if (run.Rolled && !Save(run)) return false;
        Show(run, more: true);
        await NextAsync();
        run.Answered();
        return StillThere(run);
    }

    // ---- what an event does

    private async ValueTask<Flow> DoAsync(ScriptRun run, Act[] acts)
    {
        foreach (var act in acts)
        {
            if (++run.Acts > ScriptCompiler.MaxWay)
            {
                Complain?.Invoke($"line {act.Line}: the event does more than {ScriptCompiler.MaxWay} things and was cut; what it had not saved is dropped");
                run.Pending.Clear();
                run.Goes = -1;
                return Flow.End;
            }

            switch (act)
            {
                case SayAct or PageAct:
                    if (act is SayAct say ? await SayAsync(run, say.Text) : await NextPageAsync(run)) break;
                    await BusyAsync(run);
                    run.Pending.Clear();
                    return Flow.End;
                case IfAct i:
                    if (await DoAsync(run, i.When(this, run) != 0 ? i.Then : i.Else) is var branch and not Flow.On) return branch;
                    break;
                case SetAct set:
                    Set(run, set);
                    break;
                case GoAct go:
                    (run.Goes, run.GoesTalking) = (go.Step, go.Talk);
                    return Flow.End;
                case StopAct:
                    return Flow.End;
                case AgainAct:
                    return Flow.Again;
                case ChooseAct choose:
                    if (await ChooseAsync(run, choose) is var chosen and not Flow.On) return chosen;
                    break;
                case InputAct input:
                    if (await InputAsync(run, input) == Flow.End) return Flow.End;
                    break;
                case ChooseSkillAct skill:
                    if (await ChooseSkillAsync(run, skill) == Flow.End) return Flow.End;
                    break;
                case TrainSkillAct train:
                    if (await TrainSkillAsync(run, train) == Flow.End) return Flow.End;
                    break;
                case PayAct pay:
                    if (await PayAsync(run, pay) == Flow.End) return Flow.End;
                    break;
                case OpenPathAct open:
                    if (Player is PlayerEntity client && client.OfferSkillPath(TalkingTo)) break; // the window takes the choice
                    if (await DoAsync(run, open.Otherwise) is var asked and not Flow.On) return asked;
                    break;
                case SetPathAct path:
                    if (SetPath(run, path)) break;
                    run.Pending.Clear();
                    if (path.Otherwise is { } otherwise) await DoAsync(run, otherwise);
                    else await BusyAsync(run);
                    return Flow.End;
            }
        }

        return Flow.On;
    }

    private void Set(ScriptRun run, SetAct set)
    {
        long value = set.Value;
        if (set.Draw is var (low, high, unit) && Player is PlayerEntity p)
        {
            run.Rolled = true;
            value = p.RollInclusive(low, high) * (long)unit;
        }

        run.Pending[set.Flag] = (int)Math.Clamp(set.Adds ? run.Get(set.Flag) + value : set.FromNow ? run.Now + value : value, set.Min, set.Max);
    }

    internal static readonly DateTimeOffset Epoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>This moment as it is saved: seconds since the start of 2026 by the clock of the server (an int holds them to 2094). The quests of the server's own classes save theirs in the same way</summary>
    internal int Now => Player is PlayerEntity p ? Seconds(p.UtcNow) : 0;

    private static int Seconds(DateTimeOffset moment) => (int)Math.Clamp(Math.Floor((moment - Epoch).TotalSeconds), int.MinValue, int.MaxValue);

    /// <summary>How long that is, as both languages write it, rounded up to a minute: <c>22 h</c>, <c>1 h 5 min</c>, and <c>0 min</c> when it is over</summary>
    internal static string Lasting(long seconds)
    {
        var minutes = Minutes(seconds);
        return minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";
    }

    private static long Minutes(long seconds) => Math.Max(0, (seconds + 59) / 60);

    /// <summary>The same for the panel, which is not a clock: whole hours, rounded up, until the last one</summary>
    private static string About(long seconds) => Lasting(AboutSeconds(seconds));

    private static long AboutSeconds(long seconds) => seconds > 3600 ? (seconds + 3599) / 3600 * 3600 : seconds;

    private async Task<Flow> ChooseAsync(ScriptRun run, ChooseAct choose)
    {
        while (true)
        {
            if (!Save(run)) return Flow.End;
            var options = choose.Options.Where(o => o.When is null || o.When(this, run) != 0).ToArray();
            Show(run, more: false);
            var answer = await ChoiceAsync(false, [.. options.Select(o => Read(o.Text, run))]);
            run.Answered();
            if (!StillThere(run))
            {
                await BusyAsync(run);
                return Flow.End;
            }

            var flow = await DoAsync(run, options[answer].Then);
            if (flow != Flow.Again) return flow;
            if (++run.Answers >= MaxAnswers) return Flow.End;
            await NextPageAsync(run); // what the option said is read before the question comes again
        }
    }

    /// <summary>The skill path, once, as the engine allows it; false when it did not hold</summary>
    private bool SetPath(ScriptRun run, SetPathAct path)
    {
        // for ever, so nothing else may be open: a trade or a shop would hide the question from him
        if (Player.Player.SkillGroup != 0 || !StillThere(run) || (Player as PlayerEntity)?.WhyNot(Activity.Found) is not (null or { Reason: Reason.Dialog })) return false;
        _choosing = true;
        try
        {
            Player.Skills.SetSkillGroup(path.Path == 1 ? ESkillGroup.BRANCH_A : ESkillGroup.BRANCH_B);
        }
        finally
        {
            _choosing = false;
        }

        return Player.Player.SkillGroup != 0;
    }

    /// <summary>What it gives to this player: some items are for a class or a path only</summary>
    /// <param name="draw">For the payment: what stands between two numbers is drawn. A page that shows the prize has the least of it, so that it promises no more than he gets</param>
    internal QuestReward RewardOf(PayAct pay, int back = 0, bool draw = false) => pay.Pick is { } pick ? RewardOf(pay with { Pick = null, Reward = pick.Of(State.GetFlag(ScriptPick.Roll)) }) : new(Drawn(pay.Reward.YangFrom, pay.Reward.Yang, draw) + (uint)back, ExperienceOf(pay.Reward, draw, script.ComesAgain),
        [.. pay.Reward.Items.Where(i => i.IsFor(ScriptCompiler.ClassNames[ClassIndex], ScriptCompiler.PathNames[(int)Player.Player.SkillGroup is var group and <= 2 ? group : 0])).Select(i => new QuestRewardItem(i.Item, i.Count))]);

    /// <summary>
    /// <c>finish</c> and <c>pay</c>: the prize, the state, its flags and the mark are one write unit (<see cref="Quest.CompleteAsync"/>). A payment that was paid
    /// is not paid again, and what is set with it is set all the same, so that nobody is stuck. A refusal ends the event and changes nothing
    /// </summary>
    private async Task<Flow> PayAsync(ScriptRun run, PayAct pay)
    {
        try
        {
            return await PayOnceAsync(run, pay);
        }
        finally
        {
            // paid or refused: an equipment change during the write must not keep a bonus that was not written
            if (pay.Bonuses.Length > 0) (Player as PlayerEntity)?.RefreshLastingBonuses();
        }
    }

    /// <summary>What goes in the unit of a payment besides the prize: the numbers of the server, and the rows of the bonuses for a time, as a potion's</summary>
    private void Alongside(PayAct pay)
    {
        Add(pay);
        if (Player is PlayerEntity p && pay.Boosts.Length > 0)
            p.QueueAffectsWith([.. Better(p, pay).Select(b => new AffectData(PlayerEntity.QuestBoostAffect, (byte)b.Bonus.Type, b.Bonus.Value, 0, b.Seconds, 0))]);
    }

    /// <summary>The bonuses of the prize that are worth more than what is on him: a smaller or shorter one does not cut a bigger one that runs</summary>
    private static IEnumerable<ScriptBoost> Better(PlayerEntity p, PayAct pay) =>
        pay.Boosts.Where(b => !p.Outdoes(PlayerEntity.QuestBoostAffect, b.Bonus.Type, b.Bonus.Value, b.Seconds));

    /// <summary>After the write: the bonuses go on him</summary>
    private void Boost(PayAct pay)
    {
        if (Player is not PlayerEntity { LeftTheGame: false } p) return;
        foreach (var boost in Better(p, pay))
        {
            p.AddAffect(PlayerEntity.QuestBoostAffect, boost.Bonus.Type, boost.Bonus.Value, 0, boost.Seconds, 0);
            p.SendChatInfo(BoostLine(boost));
        }
    }

    /// <summary>Adds what this quest gave him for good to the sums of the equipment. Nothing of it is saved but the marks of the payments</summary>
    internal void AddBonuses(int[] sums)
    {
        foreach (var (mark, bonus) in script.Bonuses) if (State.GetFlag(mark) != 0) sums[(byte)bonus.Type] += bonus.Value;
    }

    private async Task<Flow> PayOnceAsync(ScriptRun run, PayAct pay)
    {
        var kept = run.Pending.ToArray();
        var back = pay.GivesBack is { } taken ? Math.Max(0, State.GetFlag(taken)) : 0; // before the payment puts it at 0
        foreach (var set in pay.Sets) Set(run, set);
        // what is kept already is not forgotten; more than a character may hold could never go back to him, so it is not taken
        var keeps = pay.KeepsIn is { } into ? (long)Math.Max(0, State.GetFlag(into)) + pay.Cost : 0;
        if (keeps > 0 && !YangLimit.Refuses(0, keeps)) run.Pending[pay.KeepsIn!] = (int)keeps;
        if (pay.Go >= 0)
        {
            ClearGoals(run, pay.Go);
            if (run.At is "" or "rest") BeginRound(run); // what is asked for accepting
        }

        if (pay.Finishes && script.Rounds && !script.EachTime) run.Pending["day"] = (Player as PlayerEntity)?.QuestDay ?? 0;
        var to = pay.Finishes ? script.Repeats || pay.GoesOn ? "" : script.Rounds ? "rest" : "done" : pay.Go >= 0 ? script.Steps[pay.Go].Name : run.At;
        var paidBefore = pay.Mark is { } old && State.GetFlag(old) != 0;
        if (pay.Mark is { } mark) run.Pending[mark] = 1;
        var takes = new List<(ItemInstance Item, byte Count)>();
        var hasAll = paidBefore || Gather(pay, takes); // chosen and taken in one step, with nothing waited for between them
        var (had, horse) = (Player.Player.HorseLevel, paidBefore ? (byte)0 : pay.NextHorse ? (byte)(Player.Player.HorseLevel + 1) : pay.Horse);
        if (horse <= had) horse = 0; // he keeps the better one
        var noHorse = !paidBefore && pay.NextHorse && had is 0 or >= HorseRules.MaxLevel;
        var result = !hasAll || noHorse ? QuestRewardResult.Unavailable
            : YangLimit.Refuses(0, keeps) ? QuestRewardResult.TooMuchGold
            : await ExchangeAsync(run.At, to, paidBefore ? null : RewardOf(pay, back, draw: true), pay.Adds.Length == 0 && pay.Boosts.Length == 0 || paidBefore ? null : () => Alongside(pay), Flags(run), takes, paidBefore ? 0 : pay.Cost, horse);
        if (result == QuestRewardResult.Granted)
        {
            if (!paidBefore) Boost(pay);
            run.Pending.Clear();
            run.At = to;
            if (pay.GivesBack is { } name) run.GivenBack = (name, back);
            if (pay.Finishes) run.Shows = QuestPageState.Ready;
            if (pay.Notice is { } notice && !paidBefore) Ring(notice, run);
            if (pay.Go < 0) return Flow.On;
            ArmLimit();
            if (pay.Talks) (run.Goes, run.GoesTalking, run.Moved) = (pay.Go, true, true);
            else run.Entered++;
            return Flow.End;
        }

        if (hasAll && result == QuestRewardResult.Unavailable && !State.Fits(Flags(run))) Complain?.Invoke($"line {pay.Line}: nothing was paid, because what his quests remember has no room for one name more");
        run.Pending.Clear();
        if (result == QuestRewardResult.WrongState) return Flow.End; // another answer was first: it has said what there is to say
        foreach (var (flag, value) in kept) run.Pending[flag] = value; // for what 'otherwise' asks; the refused payment itself left nothing
        if (pay.Otherwise is { } otherwise) await DoAsync(run, otherwise);
        else
        {
            run.Pending.Clear();
            if (!hasAll) Tell(run, Texts.Quests.Missing);
            else if (Step is { Hunted.Length: > 0 } && result is (QuestRewardResult.NoSpace or QuestRewardResult.TooMuchGold))
                Tell(run, Texts.Quests.PrizeWaits); // the same words for both: which one it is would tell what the prize is
            else if (result != QuestRewardResult.NoSpace) await BusyAsync(run);
            else if (script.Full is { } full) await SayAsync(run, full);
            else Tell(run, Files?.Find(QuestTexts.Realm, "full") ?? Texts.Quests.Full);
        }

        return Flow.End;
    }

    /// <summary>The stacks that hold what the payment takes, the first of the bag first. What is held for something else is not his to give. False: he lacks some of it</summary>
    private bool Gather(PayAct pay, List<(ItemInstance Item, byte Count)> takes)
    {
        if (Player.Player.Gold < pay.Cost) return false;
        foreach (var (items, count) in pay.Takes)
        {
            var (wanted, left) = (Mine(items), count);
            foreach (var stack in Player.Inventory.Items)
            {
                if (left == 0) break;
                if (!IsFree(stack, wanted) || stack.Count == 0 || takes.Exists(t => t.Item == stack)) continue; // two names may be one item for his class
                var take = (byte)Math.Min(stack.Count, left);
                takes.Add((stack, take));
                left -= take;
            }

            if (left > 0) return false;
        }

        return true;
    }

    /// <summary>In the unit of the payment: both are written, or neither</summary>
    private void Add(PayAct pay)
    {
        foreach (var (number, by) in pay.Adds)
            AddServerFlag(number.Replace("{kingdom}", ((byte)Player.Player.Empire).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), by);
    }

    /// <summary>The players of the map read it, each in his language; what comes within a minute of the last one of this quest there is not said again</summary>
    private void Ring(ScriptText notice, ScriptRun run)
    {
        if (Files is null || Player is not PlayerEntity { Map: { } map, ServerFlags: { } flags } p || !flags.Allow($"notice:{script.Id}:{map.Name}", TimeSpan.FromMinutes(1), p.Time)) return;
        foreach (var entity in map.Entities) if (entity is PlayerEntity one) one.SendChatNotice(ReadIn(one.Language, notice, run, QuestTexts.NoticeMax));
    }
}
