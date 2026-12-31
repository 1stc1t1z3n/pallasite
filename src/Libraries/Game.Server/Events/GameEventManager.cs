using System.Collections.Concurrent;
using Pallasite.API;
using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Quest;

namespace Pallasite.Game;

/// <summary>
/// The NPC events every player of a host shares (shops), registered at startup: one registry for each host, owned by its services, so the
/// servers of one process (tests) do not pile their shops on one person. Per-player events (quests) live on the player's quest instances (<see cref="Quest.Quest.RegisterNpcClickEvent"/>) and go away with the player.
/// </summary>
public sealed class GameEventManager
{
    internal struct NpcClickEvent
    {
        public string Name { get; set; }
        public uint NpcId { get; set; }
        public Func<IPlayerEntity, uint, Task> Callback { get; set; }
        public Func<IPlayerEntity, bool>? Condition { get; set; }

        /// <summary>The button of the choice when an NPC has several events, in the player's language; <see cref="Name"/> when there is none</summary>
        public Text? Label { get; set; }

        /// <summary>An event of a quest of this player: what it says goes on in the window of the menu. Another one (a shop) finds the menu closed</summary>
        public bool OfAQuest { get; init; }

        /// <summary>
        /// Of a quest of this player, for this person: null when its step under way asks for no talk with him (an offer is none); else whether he has had
        /// that talk in this step already
        /// </summary>
        public Func<bool?>? Step { get; init; }

        public readonly string LabelFor(IPlayerEntity player) => Label?.Format(player.Language) ?? Name;
    }

    internal struct NpcGiveEvent
    {
        public string Name { get; set; }
        public uint NpcId { get; set; }
        public Func<IPlayerEntity, ItemInstance, byte, Task> Callback { get; set; }
        public Func<IPlayerEntity, ItemInstance, byte, bool>? Condition { get; set; }

        /// <summary>As <see cref="NpcClickEvent.OfAQuest"/></summary>
        public bool OfAQuest { get; init; }
    }

    // Copy-on-write arrays: lock-free reads from any connection thread, atomic registration.
    private readonly ConcurrentDictionary<uint, NpcClickEvent[]> _npcClickEvents = new();
    private readonly ConcurrentDictionary<uint, NpcGiveEvent[]> _npcGiveEvents = new();

    /// <summary>The click + give events of this host registered for an NPC (tests)</summary>
    internal int CountNpcEvents(uint npcId) =>
        (_npcClickEvents.TryGetValue(npcId, out var click) ? click.Length : 0) +
        (_npcGiveEvents.TryGetValue(npcId, out var give) ? give.Length : 0);

    /// <summary>A step under way of a quest of this player asks for a talk with this person</summary>
    internal static bool AStepAsks(uint npcId, IPlayerEntity player)
    {
        foreach (var quest in player.Quests.Values)
        {
            if (quest is not Quest.Quest q) continue;
            foreach (var e in q.NpcClickEvents)
            {
                if (e.NpcId == npcId && e.Step?.Invoke() is not null && (e.Condition is null || e.Condition(player))) return true;
            }
        }

        return false;
    }

    public Task OnNpcClickAsync(uint npcId, IPlayerEntity player, uint entityVid) => OnNpcClickAsync(npcId, player, entityVid, null);

    /// <param name="door">
    /// The person is also the guard of a dungeon and <see cref="AStepAsks"/>: only the steps under way are heard, no offer and no shop. Once he has had
    /// one of those talks, the door is offered beside them, so that a talk that can be asked for again never closes the way in
    /// </param>
    internal async Task OnNpcClickAsync(uint npcId, IPlayerEntity player, uint entityVid, (Text Label, Func<Task> Open)? door)
    {
        ArgumentNullException.ThrowIfNull(player);

        // a click on a person ends an old dialog that still waits (the client may have closed its window with an answer the server could not use)
        // and begins the new one. Nothing is paid twice: a prize is paid in one step that moves the quest on, and no dialog waits while it is paid
        // a question the server asked by itself (the dungeon's entry) is not a talk with a person: it ends by its own answer or time. The menu
        // of a person with several events is an old talk: the click ends it and begins the new one
        if (player.CurrentQuest is Quest.InternalQuest { AskedByServer: true }) return;
        player.CurrentQuest?.Cancel();
        if (player is World.Entities.PlayerEntity clicker) clicker.ClickedVid = entityVid;

        var events = new List<NpcClickEvent>();
        if (_npcClickEvents.TryGetValue(npcId, out var shared))
        {
            events.AddRange(shared);
        }

        foreach (var quest in player.Quests.Values)
        {
            if (quest is Quest.Quest q)
            {
                events.AddRange(q.NpcClickEvents.Where(e => e.NpcId == npcId));
            }
        }

        events.RemoveAll(e => e.Condition is not null && !e.Condition(player));
        if (door is var (label, open))
        {
            events.RemoveAll(e => e.Step?.Invoke() is null);
            if (events.Exists(e => e.Step!() == true)) events.Add(new NpcClickEvent { Name = "", NpcId = npcId, Callback = (_, _) => open(), Label = label });
        }

        if (events.Count > 1)
        {
            // todo make sure interface IPlayerEntity is enough
            var internalQuest = player.GetQuestInstance<InternalQuest>();

            if (internalQuest is null)
            {
                return;
            }

            var selected = await internalQuest.SelectQuestAsync(events.Select(e => e.LabelFor(player)));
            if (selected >= events.Count)
            {
                internalQuest.EndQuest(); // Close: no event runs, nothing is paid, the window shuts
                return;
            }

            if (!events[selected].OfAQuest)
            {
                internalQuest.EndQuest();
            }

            await events[selected].Callback(player, entityVid);

            return;
        }

        if (events.Count == 0)
        {
            return;
        }

        await events[0].Callback(player, entityVid);
    }

    /// <summary>
    /// A quest of this player takes the item that is being given to this NPC (its give event holds its condition): an NPC that also refines
    /// (the village blacksmith) hands the item to the quest, not to the refining window
    /// </summary>
    internal static bool AQuestTakes(uint npcId, IPlayerEntity player, ItemInstance item, byte count)
    {
        foreach (var quest in player.Quests.Values)
        {
            if (quest is not Quest.Quest q) continue;
            foreach (var e in q.NpcGiveEvents)
            {
                if (e.NpcId == npcId && (e.Condition is null || e.Condition(player, item, count))) return true;
            }
        }

        return false;
    }

    /// <param name="count">How many of the stack the player gave (CG 83; 1 up to the stack's count)</param>
    public async Task OnNpcGiveAsync(uint npcId, IPlayerEntity player, ItemInstance item, byte count)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.CurrentQuest is not null)
        {
            return; // a dialog still waits for this player's answer (see Quest.WaitAsync)
        }

        var events = new List<NpcGiveEvent>();
        if (_npcGiveEvents.TryGetValue(npcId, out var shared))
        {
            events.AddRange(shared);
        }

        foreach (var quest in player.Quests.Values)
        {
            if (quest is Quest.Quest q)
            {
                events.AddRange(q.NpcGiveEvents.Where(e => e.NpcId == npcId));
            }
        }

        events.RemoveAll(e => e.Condition is not null && !e.Condition(player, item, count));
        if (events.Count > 1)
        {
            // todo make sure interface IPlayerEntity is enough
            var internalQuest = player.GetQuestInstance<InternalQuest>();

            if (internalQuest is null) return;

            var selected = await internalQuest.SelectQuestAsync(events.Select(e => e.Name));
            if (selected >= events.Count)
            {
                internalQuest.EndQuest(); // Close: nothing is given
                return;
            }

            if (!events[selected].OfAQuest)
            {
                internalQuest.EndQuest();
            }

            await events[selected].Callback(player, item, count);

            return;
        }

        if (events.Count == 0)
        {
            return;
        }

        await events[0].Callback(player, item, count);
    }

    /// <summary>
    /// Runs an NPC event started by a packet handler without holding the connection's packet loop: the event runs
    /// there until it waits for the player (a [NEXT] page or a choice), and the rest runs when the answer comes in,
    /// inside QuestAnswerHandler on the same loop (the quest keeps the waiting state, per player). Awaiting the
    /// whole event in the handler would wait for an answer that this loop itself has to read (a deadlock).
    /// </summary>
    // ponytail: since ADR-001 step 3 a packet handler of a player in the game runs on the tick, under its
    // synchronization context, and an event it starts resumes there after an await (a database or cache call lets the
    // tick go meanwhile). Only a handler that runs off the tick (no tick running, or the player not in the world yet)
    // resumes on the thread pool, beside the connection's next packets; a quest that consumes a given item still
    // checks and takes it in one step, with no await in between (TakeItemAsync).
    internal static void RunWithoutWaiting(Task npcEvent, ILogger logger)
    {
        if (npcEvent.IsCompletedSuccessfully || npcEvent.IsCanceled)
        {
            return;
        }

        _ = npcEvent.ContinueWith(t => LogFailure(t.Exception!, logger), CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // ponytail: one error per 10 s for the whole server (a client can repeat a failing click), like QuestAnswerHandler
    private static long _lastFailureAt = -10_000;

    private static void LogFailure(AggregateException exception, ILogger logger)
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastFailureAt);
        if (now - last >= 10_000 && Interlocked.CompareExchange(ref _lastFailureAt, now, last) == last)
        {
            logger.LogError(exception, "NPC event failed");
        }
    }

    /// <summary>An event of this host for every player (e.g. a shop). Per-player events belong on a quest.</summary>
    public void RegisterNpcClickEvent(string name, uint npcId, Func<IPlayerEntity, uint, Task> callback,
        Func<IPlayerEntity, bool>? condition = null, Text? label = null)
    {
        var e = new NpcClickEvent { Name = name, NpcId = npcId, Callback = callback, Condition = condition, Label = label };
        _npcClickEvents.AddOrUpdate(npcId, _ => [e], (_, old) => [..old, e]);
    }

    /// <summary>An event of this host for every player. Per-player events belong on a quest.</summary>
    public void RegisterNpcGiveEvent(string name, uint npcId,
        Func<IPlayerEntity, ItemInstance, byte, Task> callback, Func<IPlayerEntity, ItemInstance, byte, bool>? condition = null)
    {
        var e = new NpcGiveEvent { Name = name, NpcId = npcId, Callback = callback, Condition = condition };
        _npcGiveEvents.AddOrUpdate(npcId, _ => [e], (_, old) => [..old, e]);
    }
}