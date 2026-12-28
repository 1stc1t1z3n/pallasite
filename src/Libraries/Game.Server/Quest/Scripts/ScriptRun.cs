namespace Pallasite.Game.Quest.Scripts;

/// <summary>
/// One event of a player while it runs: what it changed and did not save yet, the page being written, and the fuse. It is made for an event that does
/// something and dies with it: a talk that is left in the middle leaves nothing behind
/// </summary>
internal sealed class ScriptRun(ScriptQuest quest, string? person, int now)
{
    /// <summary>The person of the talk, or null: then a line is a line of the chat</summary>
    public string? Person { get; } = person;

    /// <summary>The step the player was in when the event last looked: a change of it from elsewhere ends the event</summary>
    public string At { get; set; } = quest.State.Name;

    public Dictionary<string, int> Pending { get; } = new(StringComparer.Ordinal);

    public List<WrappedLine> Page { get; } = [];

    public int Pages { get; set; }

    public QuestPageState Shows { get; set; } = QuestPageState.Running;

    /// <summary>The one reading of the clock for all that the event asks and saves (<see cref="ScriptQuest.Now"/>), made again after each answer</summary>
    public int Now { get; private set; } = now;

    /// <summary>He is asked to begin: a page that is left open over the end of its period begins nothing</summary>
    public bool Offers { get; init; }

    /// <summary>Things done since the last answer: above <see cref="ScriptCompiler.MaxWay"/> the event is cut</summary>
    public int Acts { get; set; }

    /// <summary>He answered, which took what time it took</summary>
    public void Answered() => (Acts, Now) = (0, quest.Now);

    public int Answers { get; set; }

    /// <summary>A <c>chance</c> or a wait was rolled: what followed from it is saved before he is waited for, so that leaving does not roll it again</summary>
    public bool Rolled { get; set; }

    /// <summary>The item he used gave him a hunt, drawn from its list</summary>
    public bool Drew { get; set; }

    public int Entered { get; set; }

    /// <summary>The step to go to when the event ends, or -1; <see cref="GoAct.Beginning"/> is before the first</summary>
    public int Goes { get; set; } = -1;

    public bool GoesTalking { get; set; }

    /// <summary>A payment took him to the step he goes on talking in: he is there already</summary>
    public bool Moved { get; set; }

    /// <summary>The yang that went back to him in this event, for the words that follow: it is not saved any more</summary>
    public (string Name, int Yang)? GivenBack { get; set; }

    /// <summary>The stack he used: the event ends when it is not his any more</summary>
    public Pallasite.API.Core.Models.ItemInstance? Used { get; init; }

    /// <summary>The skill he chose, with the level and the cost it had then</summary>
    public Skills.GrandMasterTraining.Choice? Skill { get; set; }

    /// <summary>Whether the training worked; null before it</summary>
    public bool? Trained { get; set; }

    public int Get(string flag) => Pending.TryGetValue(flag, out var value) ? value : quest.State.GetFlag(flag);
}
