using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Skills;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.Persistence;

/// <summary>
/// Write-behind for players and items (ADR-003). Callers enqueue immutable snapshots and go on; one consumer
/// coalesces what is queued (last write per item <see cref="Guid"/> and per player wins), writes each batch in
/// one transaction and only then updates the cache. FIFO with a single consumer, so batches commit in the order
/// the changes were made: a crash keeps a prefix of the changes, never a later change without an earlier one.
/// Changes made inside <see cref="BeginUnit"/> (gold and item of a shop deal) are never split between batches.
/// A player's affects are written whole (<see cref="SaveAffects"/>), coalesced like the player row; a skill row
/// (<see cref="SaveSkill"/>) is coalesced per player and skill, a player's quick slots
/// (<see cref="SaveQuickSlotsCommittedAsync"/>) and the prices of the last shops (<see cref="SaveShopPrices"/>) whole, like the affects.
/// Every change carries the character and the session number of whoever wrote it (<see cref="PlayerSession"/>):
/// the batch's transaction first locks the rows of those characters and reads their number, and a change of a
/// session older than the database's is refused, so a core that holds a character that was selected again since
/// (here or in another core) writes nothing of it. A unit with a refused change is refused whole.
/// Stopping the host drains the queue (<see cref="StopAsync"/>); disposing without stopping does not.
/// </summary>
public sealed partial class WriteBehindQueue : IHostedService, IDisposable
{
    internal const int MAX_BATCH = 256;
    private const int PENDING_WARNING = 10_000;
    private const int MAX_ATTEMPTS = 5;
    private static readonly double[] AloneDelays = [0.2, 1, 2]; // times RetryBaseDelay: 200 ms, 1 s, 2 s
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(30);

    private static readonly Meter Meter = new("Pallasite:Persistence");
    private static readonly Counter<long> DeadLetterCounter = Meter.CreateCounter<long>("WriteBehindDeadLetters");
    private static readonly Counter<long> StaleSessionCounter = Meter.CreateCounter<long>("WriteBehindStaleSessionWrites");
    private static readonly Counter<long> RetryCounter = Meter.CreateCounter<long>("WriteBehindRetries");
    private static readonly Histogram<double> BatchMs = Meter.CreateHistogram<double>("WriteBehindBatchMs", "ms", "Time to commit one batch, retries included");

    /// <summary>The queue the gauges read: the one of the running server (a test that builds several reads the latest)</summary>
    private static WriteBehindQueue? _live;

    // read by the metrics collector, not by the tick: nothing here allocates on the game's thread
    static WriteBehindQueue()
    {
        Meter.CreateObservableGauge("WriteBehindPending", () => _live?.Pending ?? 0, description: "Changes waiting to be written");
        Meter.CreateObservableGauge("WriteBehindOldestWaitSeconds", () => _live?.OldestWait.TotalSeconds ?? 0, "s", "Age of the oldest change that is not written yet");
        Meter.CreateObservableCounter("WriteBehindCommitted", () => _live?.Committed ?? 0, description: "Changes written since the start");
    }

    private readonly Channel<Op> _channel = Channel.CreateUnbounded<Op>(new UnboundedChannelOptions { SingleReader = true });

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<WriteBehindQueue> _logger;
    private readonly CancellationTokenSource _kill = new();
    private readonly Task _loop;
    private readonly AsyncLocal<List<Op>?> _unit = new();
    // (player, session number): the refusal of an old session never blocks the one that replaced it
    private readonly ConcurrentDictionary<(uint, long), byte> _deadPlayers = new();
    private readonly ConcurrentDictionary<uint, PlayerSession> _current = new(); // the latest session of each player in this core
    private long _pending;

    // When the changes waiting were queued, without a byte on each of them (the channel holds thousands, and each change is paid by every shot,
    // every pickup): every second, and when the queue goes from empty to busy, a sample (how many changes were queued before, and when). The
    // queue is FIFO, so the oldest waiting change is the next one after Committed; the last sample from before it says when it was queued, to about a second.
    private const int RING = 128; // a power of two: the slot is a mask // two minutes of one-second samples; older backlog reads as the oldest sample
    private const int SAMPLE_MS = 1000;
    private readonly long[] _ringBefore = new long[RING];
    private readonly int[] _ringAt = new int[RING];
    private readonly object _ringLock = new();
    private long _ringWrites; // a long: it never wraps, and the slot is the low bits (a negative int would throw in the tick)
    // the newest sample that left the ring while it still covered a change waiting: a backlog older than the ring keeps growing
    private int _anchorAt;
    private bool _hasAnchor;
    private int _lastSampleAt;
    private bool _lagging; // the lag line was logged and the queue has not caught up since
    private long _committed;
    private long _deadLettered;
    private long _staleRefused;
    private int _disposed;
    private volatile bool _stopping; // StopAsync or Dispose began: nothing new is taken

    // Reused by the single consumer
    private readonly Changes _changes = new();
    private readonly Op[] _single = new Op[1];
    private readonly List<Op> _batch = new();
    private readonly List<TaskCompletionSource> _flushes = new();
    private readonly List<Guid> _deleteIds = new();
    private readonly List<Guid> _saveIds = new();
    private readonly List<uint> _playerIds = new();
    private readonly List<uint> _affectPlayerIds = new();
    private readonly List<uint> _quickPlayerIds = new();
    private readonly List<(uint Id, long Number)> _keys = new();
    private readonly List<(uint Id, long Number)> _refusedKeys = new();
    private readonly List<uint> _checkIds = new();
    private readonly Dictionary<uint, long> _dbNumbers = new();
    private readonly List<Op> _valid = new();
    private readonly List<Op> _refused = new();
    private bool _commitStarted; // the commit of the attempt began: it may have landed even if it threw
    private bool _maybeLanded; // an attempt of this batch began its commit and failed: whether it wrote is unknown

    public WriteBehindQueue(IServiceScopeFactory scopeFactory, ILogger<WriteBehindQueue> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _live = this;
        // Runs from construction, not from StartAsync: code without a host (tools, tests) still gets its writes.
        // The token is read here: a Dispose right after the constructor (a crash at startup) may dispose _kill
        // before the task runs, and _kill.Token would then throw ObjectDisposedException.
        var kill = _kill.Token;
        _loop = Task.Run(() => RunAsync(kill));
    }

    /// <summary>
    /// A unit of changes that the database could not take while it answered (dead letter). The game server
    /// disconnects these players, so the next login reads them from the database again (the source of truth).
    /// Raised on the consumer thread.
    /// </summary>
    public event Action<uint, long>? PlayerDeadLettered;

    /// <summary>
    /// A change of this session (player, number) was refused because the database is at a later session of the
    /// player: this one writes nothing more and must leave the world. Raised on the consumer thread.
    /// </summary>
    public event Action<uint, long>? SessionSuperseded;

    /// <summary>Changes enqueued and not yet committed</summary>
    public long Pending => Interlocked.Read(ref _pending);

    /// <summary>
    /// How long the oldest change that is not written yet has waited, to about a second (zero when nothing waits). While the database is down it
    /// grows by the second; between two batches it still counts the changes that waited for the one being written
    /// </summary>
    public TimeSpan OldestWait
    {
        get
        {
            if (Pending == 0) return TimeSpan.Zero;
            var next = Committed + 1; // the number of the oldest change that waits
            lock (_ringLock)
            {
                var have = (int)Math.Min(_ringWrites, RING);
                for (var k = 1; k <= have; k++)
                {
                    var i = (int)((_ringWrites - k) & (RING - 1));
                    // the newest sample taken before that change was queued
                    if (_ringBefore[i] < next) return TimeSpan.FromMilliseconds(unchecked(Now() - _ringAt[i]));
                }

                // none in the ring: the backlog is older than its samples; the one that left it covers it, else the oldest we have
                if (_hasAnchor) return TimeSpan.FromMilliseconds(unchecked(Now() - _anchorAt));
                if (have > 0) return TimeSpan.FromMilliseconds(unchecked(Now() - _ringAt[(int)((_ringWrites - have) & (RING - 1))]));
            }

            return TimeSpan.Zero;
        }
    }

    /// <summary>Tests start the counter of samples near the limit of an int with this</summary>
    internal long SamplesWritten { set { lock (_ringLock) _ringWrites = value; } }

    /// <summary>The clock of the samples (the host's <see cref="TimeProvider"/>; tests move it)</summary>
    internal TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>Milliseconds of that clock, wrapping like an int; a difference of two is right across the wrap</summary>
    private int Now() => unchecked((int)(Time.GetTimestamp() / (Time.TimestampFrequency / 1000)));

    /// <summary>Called by whoever queued <paramref name="changes"/> changes, after counting them: takes a sample when the queue was empty or the last is a second old. No allocation</summary>
    private void Sample(long pending, int changes)
    {
        var now = Now();
        if (pending != changes && unchecked(now - Volatile.Read(ref _lastSampleAt)) < SAMPLE_MS) return;
        lock (_ringLock)
        {
            _lastSampleAt = now;
            if (pending == changes) _hasAnchor = false; // the queue was empty: an anchor of an earlier backlog says nothing
            var i = (int)(_ringWrites++ & (RING - 1));
            if (_ringWrites > RING && _ringBefore[i] < Committed + 1)
            {
                // the sample that is leaving still says when the next change to be written was queued
                _anchorAt = _ringAt[i];
                _hasAnchor = true;
            }

            _ringBefore[i] = Committed + pending - changes;
            _ringAt[i] = now;
        }
    }

    /// <summary>The queue said it is late and has not caught up since. With nothing waiting it has, whether or not the writer has come to say so</summary>
    internal bool Lagging => _lagging && Pending > 0;

    /// <summary>The oldest change may wait this long before the queue says so in the log (zero turns the line off)</summary>
    internal TimeSpan LagLimit { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Changes committed since start, in enqueue order (dead letters count as done)</summary>
    internal long Committed => Interlocked.Read(ref _committed);

    /// <summary>Writes that gave up (dead letters and stale sessions) since the start; read by the management API</summary>
    public long Refused => Interlocked.Read(ref _deadLettered) + Interlocked.Read(ref _staleRefused);

    internal long DeadLettered => Interlocked.Read(ref _deadLettered);

    /// <summary>Units refused because they came from a session older than the database's (not dead letters)</summary>
    internal long StaleRefused => Interlocked.Read(ref _staleRefused);

    /// <summary>First wait between two attempts of a batch; doubles each time, up to 30 s</summary>
    internal TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(1);

#pragma warning disable VSTHRD003 // the loop was started by this instance
    internal Task Loop => _loop;

    /// <summary>
    /// Until the returned scope is disposed, the changes of this flow (also across awaits) are held and then
    /// queued as one unit, which a batch never splits: both or neither reach the database. Nested calls join
    /// the outer unit. A unit carries a write of every character it changes: the number checked is the writer's.
    /// </summary>
    public UnitScope BeginUnit()
    {
        if (_unit.Value is not null)
        {
            return default;
        }

        _unit.Value = new List<Op>();
        return new UnitScope(this);
    }

    /// <summary>
    /// Like <see cref="BeginUnit"/>, but for a flow that ends the unit on purpose: <see cref="UnitScope.CommitAsync"/> (queued and
    /// waited for). Disposed without it (an exception between, an early return) the unit is dropped and none of its rows is written, so the memory the flow puts back and
    /// the database agree. <see cref="BeginUnit"/> keeps queueing at Dispose, which the flows that never commit rely on.
    /// </summary>
    public UnitScope BeginCommitUnit()
    {
        if (_unit.Value is not null)
        {
            return default;
        }

        _unit.Value = new List<Op>();
        return new UnitScope(this, dropUncommitted: true);
    }

    private void DropUnit() => _unit.Value = null;

    private void EndUnit()
    {
        var ops = _unit.Value;
        _unit.Value = null;
        if (ops is { Count: > 0 })
        {
            Write(new Op(default, null, null, ops.ToArray(), null), ops.Count);
        }
    }

    // Not async: clearing the unit has to reach the caller (an async method would restore its AsyncLocal)
    private Task EndUnitCommittedAsync()
    {
        var ops = _unit.Value;
        _unit.Value = null;
        return ops is { Count: > 0 }
            ? EnqueueCommittedAsync(new Op(default, null, null, ops.ToArray(), null))
            : Task.CompletedTask;
    }

    /// <summary>Inserts or updates the item row (by <see cref="ItemInstance.Id"/>, given one if empty)</summary>
    public void SaveItem(ItemInstance item, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.IsKey) return; // a key of a dungeon is never a row
        if (item.Id == Guid.Empty)
        {
            item.Id = Guid.NewGuid();
        }

        var writer = WriterOf(item.PlayerId, session);
        if (_deadPlayers.ContainsKey(KeyOf(writer, item.PlayerId)))
        {
            return; // see SavePlayer
        }

        Enqueue(new Op(ItemSave(item), null, null, null, null, writer));
    }

    /// <summary>Deletes the item row; <paramref name="playerId"/> is the owner (whose dead letter discards it)</summary>
    public void DeleteItem(Guid id, uint playerId, PlayerSession? session)
    {
        Enqueue(new Op(ItemDelete(id, playerId), null, null, null, null, WriterOf(playerId, session)));
    }

    /// <summary>
    /// Like <see cref="SaveItem"/>, but completes when the row is committed and throws if it was dead-lettered.
    /// For changes others can see right away (an item on the ground). Inside <see cref="BeginUnit"/> it only
    /// joins the unit.
    /// </summary>
    public Task SaveItemCommittedAsync(ItemInstance item, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.IsKey) return Task.CompletedTask; // never a row
        if (item.Id == Guid.Empty)
        {
            item.Id = Guid.NewGuid();
        }

        return EnqueueCommittedAsync(new Op(ItemSave(item), null, null, null, null, WriterOf(item.PlayerId, session)));
    }

    /// <summary>Like <see cref="DeleteItem"/>, but as <see cref="SaveItemCommittedAsync"/></summary>
    public Task DeleteItemCommittedAsync(Guid id, uint playerId, PlayerSession? session) =>
        EnqueueCommittedAsync(new Op(ItemDelete(id, playerId), null, null, null, null, WriterOf(playerId, session)));

    /// <summary>
    /// Like <see cref="SavePlayer"/>, but completes when the row is committed and throws if it was dead-lettered
    /// or discarded (the player was dead-lettered before). For gold others can see right away (on the ground).
    /// </summary>
    public Task SavePlayerCommittedAsync(PlayerData player, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(player);
        return EnqueueCommittedAsync(new Op(default, player.Clone(), null, null, null, WriterOf(player.Id, session),
            MoveScope.Current));
    }

    private static ItemOp ItemSave(ItemInstance item)
    {
        // Refused here, on the caller: in the batch it would poison the other changes
        if (item.Sockets is not { Length: ItemInstance.SOCKET_COUNT } ||
            item.Attributes is not { Length: ItemInstance.ATTRIBUTE_COUNT })
        {
            throw new ArgumentException(
                $"An item has {ItemInstance.SOCKET_COUNT} sockets and {ItemInstance.ATTRIBUTE_COUNT} bonuses",
                nameof(item));
        }

        // Copies the slots: the item may change again before the batch is written
        return new ItemOp(false, item.Id, item.PlayerId, item.ItemId, item.Window, item.Position, item.Count,
            [.. item.Sockets], [.. item.Attributes], MoveScope.Current, item.Bound);
    }

    private static ItemOp ItemDelete(Guid id, uint playerId) =>
        new(true, id, playerId, 0, default, 0, 0, [], [], MoveScope.Current);

    private async Task EnqueueCommittedAsync(Op op, bool alone = false)
    {
        // alone: its own unit, whatever unit the flow of the caller has open
        if (!alone && _unit.Value is { } unit)
        {
            unit.Add(op);
            return;
        }

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Sample(Interlocked.Add(ref _pending, Count(op)), Count(op));
        if (!_channel.Writer.TryWrite(op with { Done = done }))
        {
            Interlocked.Add(ref _pending, -Count(op));
            throw new WriteBehindStoppedException("Write-behind already stopped");
        }

        await Task.WhenAny(done.Task, _loop);
        if (!done.Task.IsCompleted)
        {
            // only a loop that failed (a bug): a killed one fails what it did not commit (FailUncommitted)
            throw new InvalidOperationException("Write-behind failed before the change was committed");
        }

        // throws DeadLetterException if dead-lettered, WriteBehindStoppedException if killed before the commit
        await done.Task;
    }

    /// <summary>Updates the player row with a copy of <paramref name="player"/> as it is now</summary>
    public void SavePlayer(PlayerData player, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(player);
        var writer = WriterOf(player.Id, session);
        if (_deadPlayers.ContainsKey(KeyOf(writer, player.Id)))
        {
            // Dead-lettered: what is in memory includes a change the database refused; the next login reads
            // the database again (ForgetDeadLetter), so nothing of this session is written any more.
            return;
        }

        Enqueue(new Op(default, player.Clone(), null, null, null, writer, MoveScope.Current));
    }

    /// <summary>
    /// Replaces the player's saved affects with <paramref name="affects"/> (all of them, as they are now; the array
    /// is kept, so pass a new one). No I/O: safe in the tick. Discarded once the player is dead-lettered, as
    /// <see cref="SavePlayer"/>.
    /// </summary>
    public void SaveAffects(uint playerId, AffectData[] affects, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(affects);
        var writer = WriterOf(playerId, session);
        if (_deadPlayers.ContainsKey(KeyOf(writer, playerId)))
        {
            return;
        }

        Enqueue(new Op(default, null, null, null, null, new AffectsOp(playerId, affects, writer)));
    }

    /// <summary>The prices of the last shops that a character keeps</summary>
    public const int MostShopPrices = 40;

    /// <summary>
    /// Replaces the saved prices of the player's last shops with <paramref name="prices"/>, one of each item and at most <see cref="MostShopPrices"/>, in their order (the array is kept, so pass
    /// a new one). No I/O: safe in the tick. Discarded once the player is dead-lettered, as <see cref="SavePlayer"/>.
    /// </summary>
    public void SaveShopPrices(uint playerId, ShopPriceData[] prices, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(prices);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prices.Length, MostShopPrices);
        if (prices.DistinctBy(x => x.ItemId).Count() != prices.Length)
        {
            throw new ArgumentException("An item is there twice", nameof(prices)); // here, and not as a batch the database refuses
        }

        var writer = WriterOf(playerId, session);
        if (_deadPlayers.ContainsKey(KeyOf(writer, playerId)))
        {
            return;
        }

        Enqueue(new Op(default, null, null, null, null, new ShopPricesOp(playerId, prices, writer)));
    }

    /// <summary>
    /// Inserts or updates the skill's row (by player and skill) with a copy of it as it is now. No I/O: safe in the
    /// tick. Discarded once the player is dead-lettered, as <see cref="SavePlayer"/>.
    /// </summary>
    public void SaveSkill(Skill skill, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(skill);
        var writer = WriterOf(skill.PlayerId, session);
        if (_deadPlayers.ContainsKey(KeyOf(writer, skill.PlayerId)))
        {
            return;
        }

        Enqueue(new Op(default, null, null, null, null, new SkillOp(skill.Clone(), writer)));
    }

    /// <summary>
    /// The last step of founding a guild: the leader's member row and the guild id on the player's row. Queue it in a
    /// <see cref="BeginUnit"/> with the charge of the fee (the player's row): the guild gets its leader when, and only
    /// when, the yang is taken. No I/O: safe in the tick. The guild itself (name, ranks) was written before, without
    /// members, so the name was decided before anything was charged.
    /// </summary>
    public void SaveGuildFounding(uint guildId, uint leaderId, PlayerSession? session)
    {
        var writer = WriterOf(leaderId, session);
        if (_deadPlayers.ContainsKey(KeyOf(writer, leaderId)))
        {
            return;
        }

        Enqueue(new Op(default, null, null, null, null, new GuildFoundingOp(guildId, leaderId, writer)));
    }

    /// <summary>
    /// Replaces the saved state of one quest of the player (QM-03) with a copy of <paramref name="state"/>: the state name
    /// and all its flags as they are now (what is not in it any more goes). Rows saved under <see cref="QuestStateData.Replaces"/>
    /// (older ids of the quest) go too. Coalesced per player and quest. No I/O: safe in the tick, and inside
    /// <see cref="BeginUnit"/> it joins the unit (the quest step, the items and the gold of a reward are written together).
    /// Discarded once the player is dead-lettered, as <see cref="SavePlayer"/>.
    /// </summary>
    public void SaveQuestState(uint playerId, QuestStateData state, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(state);
        var writer = WriterOf(playerId, session);
        if (_deadPlayers.ContainsKey(KeyOf(writer, playerId)))
        {
            return;
        }

        Enqueue(new Op(default, null, null, null, null, new QuestOp(playerId, state, writer)));
    }

    /// <summary>
    /// Adds <paramref name="delta"/> to a flag of the server (QM-09), in the database: the write is one update that adds, so the
    /// sum of the additions is what is saved, however they are batched, and another core that adds meanwhile loses nothing. A
    /// later <see cref="SetFlag"/> of the same batch replaces what was added before it. The value stops at <see cref="GameFlag.MaxValue"/>
    /// either way. If the outcome of a commit is not known (the connection dropped while it ran), the batch is written again and the addition
    /// may count twice: a flag is a count for the story, not money. No I/O: safe in the tick, and inside
    /// <see cref="BeginUnit"/> it joins the unit.
    /// </summary>
    public void AddFlag(string name, long delta)
    {
        GameFlag.Check(name, delta);
        Enqueue(new Op(default, null, null, null, null, new FlagOp(name, delta, false)));
    }

    /// <summary>Sets a flag of the server to <paramref name="value"/> (a GM's command). Same rules as <see cref="AddFlag"/></summary>
    public void SetFlag(string name, long value)
    {
        GameFlag.Check(name, value);
        Enqueue(new Op(default, null, null, null, null, new FlagOp(name, value, true)));
    }

    /// <summary>
    /// Puts the item in the storage of the account (S2-60): inserts or updates its row there, at <paramref name="position"/>.
    /// Meant for a write unit (<see cref="BeginUnit"/>): the move of an item between the bag and the storage is the delete
    /// of one row and the save of the other, in one transaction. Never skipped: a unit of a dead-lettered character is
    /// refused whole by the consumer, so one half is never written.
    /// </summary>
    public void SaveStorageItem(Guid accountId, ItemInstance item, uint position, uint playerId,
        PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.IsKey) return; // never a row
        if (item.Sockets is not { Length: ItemInstance.SOCKET_COUNT } ||
            item.Attributes is not { Length: ItemInstance.ATTRIBUTE_COUNT })
        {
            throw new ArgumentException(
                $"An item has {ItemInstance.SOCKET_COUNT} sockets and {ItemInstance.ATTRIBUTE_COUNT} bonuses", nameof(item));
        }

        if (item.Id == Guid.Empty) throw new ArgumentException("A stored item has an id", nameof(item));
        Enqueue(new Op(default, null, null, null, null, new StorageItemOp(playerId, accountId, item.Id, false, position,
            item.ItemId, item.Count, [.. item.Sockets], [.. item.Attributes], WriterOf(playerId, session), MoveScope.Current)));
    }

    /// <summary>Takes the row of the item out of the storage of the account (see <see cref="SaveStorageItem"/>)</summary>
    public void DeleteStorageItem(Guid accountId, Guid id, uint playerId, PlayerSession? session) =>
        Enqueue(new Op(default, null, null, null, null, new StorageItemOp(playerId, accountId, id, true, 0, 0, 0, [], [],
            WriterOf(playerId, session), MoveScope.Current)));

    /// <summary>
    /// Makes the unit it is queued in conditional: before anything of the unit is written, each row of
    /// <paramref name="inStorage"/> must be in the storage of the account (and each of <paramref name="inBag"/> in the bag of
    /// the player) with the place and count it was read with, and no storage row of the account may sit at a cell of
    /// <paramref name="freeCells"/> (the top cell of an item). If one is not so, the whole unit is refused with a
    /// <see cref="StorageConflictException"/> and the rest of the batch is written. The rows checked stay locked until the commit.
    /// </summary>
    // <paramref name="around"/> closes the gap for tall items: a row of the account may sit at one of those cells only if it is listed with
    // the same id (an entry with an empty id says nothing may be there). The caller lists the cells above each free cell, where the top of a
    // tall item that covers it would be, as it read them.
    public void ExpectStorage(Guid accountId, uint playerId, IReadOnlyList<StoredRow> inStorage,
        IReadOnlyList<StoredRow> inBag, IReadOnlyList<uint> freeCells, PlayerSession? session,
        IReadOnlyList<StoredRow>? around = null)
    {
        ArgumentNullException.ThrowIfNull(inStorage);
        ArgumentNullException.ThrowIfNull(inBag);
        ArgumentNullException.ThrowIfNull(freeCells);
        Enqueue(new Op(default, null, null, null, null, new StorageExpectOp(playerId, accountId, [.. inStorage],
            [.. inBag], [.. freeCells], [.. around ?? []], WriterOf(playerId, session))));
    }

    /// <summary>
    /// Makes the unit it is queued in change a pair (docs/design/social/marriage.md), conditionally: in the transaction of the batch, before anything of the unit is
    /// written, an <see cref="PairChangeKind.Engage"/> needs neither character to be in a row, a <see cref="PairChangeKind.Marry"/> needs the row of the pair to be
    /// engaged and a <see cref="PairChangeKind.Divorce"/> needs the row of the pair to be there. If not, the whole unit is refused with a
    /// <see cref="StorageConflictException"/> and nothing of it is written (the yang, the rings). Characters are given in any order.
    /// </summary>
    /// <param name="value">For <see cref="PairChangeKind.Engage"/> the yang <paramref name="playerId"/> paid; for <see cref="PairChangeKind.Annul"/> not 0 to
    /// owe the rings and the yang back; for <see cref="PairChangeKind.Claim"/> (where <paramref name="first"/> and <paramref name="second"/> are both the
    /// character) the id of the owed row</param>
    public void ChangePair(uint playerId, PairChangeKind kind, uint first, uint second, DateTime now, PlayerSession? session, long value = 0)
    {
        if (first == second && kind != PairChangeKind.Claim) throw new ArgumentException("A pair is two characters", nameof(second));
        Enqueue(new Op(default, null, null, null, null, new StorageExpectOp(playerId, default, [], [], [], [],
            WriterOf(playerId, session), null, null, null, new PairChange(kind, Math.Min(first, second), Math.Max(first, second), now, playerId, value))));
    }

    /// <summary>
    /// Saves what a pair gained fighting together (docs/design/social/marriage.md): the values as they are now, the last of a batch winning. The row is named by
    /// its id, so a pair that was divorced meanwhile is not there to write and a new pair of the same two is not touched. No I/O: safe in the tick
    /// </summary>
    public void SavePairPoints(uint rowId, long fightUnits, int fightDay, long fightDayUnits) =>
        Enqueue(new Op(default, null, null, null, null, new PairPointsOp(rowId, fightUnits, fightDay, fightDayUnits)));

    /// <summary>
    /// Adds <paramref name="add"/> points of spirit to the guild, in the unit it is queued in (with the charge of the yang): the check is the
    /// update, in the batch's own transaction, so it runs only while the guild's spirit plus <paramref name="add"/> still fits in the maximum of its
    /// level (a spirit never saved is full). If it does not fit (another member filled it first, or the guild is gone) the unit is refused
    /// whole with a <see cref="StorageConflictException"/> and nothing is charged. The maximum is <see cref="GuildSpirit.Max"/>.
    /// </summary>
    public void FillGuildSpirit(uint playerId, uint guildId, int add, PlayerSession? session)
    {
        if (add <= 0) throw new ArgumentOutOfRangeException(nameof(add));
        Enqueue(new Op(default, null, null, null, null, new StorageExpectOp(playerId, default, [], [], [], [],
            WriterOf(playerId, session), null, null, new SpiritFill(guildId, add))));
    }

    /// <summary>
    /// Gives a plot to a guild, in the unit it is queued in (with the charge of the price): the check is the insert, in the batch's own
    /// transaction. If the plot is taken, the guild has one, is gone or <paramref name="playerId"/> no longer owns it, the unit is refused
    /// whole with a <see cref="StorageConflictException"/> and nothing is charged.
    /// </summary>
    public void ClaimGuildLand(uint playerId, uint plotId, uint guildId, DateTime now, PlayerSession? session) =>
        Enqueue(new Op(default, null, null, null, null, new StorageExpectOp(playerId, default, [], [], [], [],
            WriterOf(playerId, session), Land: new LandClaim(plotId, guildId, now))));

    /// <summary>
    /// Puts a building on a guild's plot, in the unit it is queued in (with the yang and materials it costs): the check is the insert. If
    /// <paramref name="playerId"/> no longer owns the guild, the guild lost the plot or the plot has what <paramref name="claim"/> excludes,
    /// the unit is refused whole with a <see cref="StorageConflictException"/>.
    /// </summary>
    public void ClaimGuildBuilding(uint playerId, GuildBuildingClaim claim, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(claim);
        Enqueue(new Op(default, null, null, null, null, new StorageExpectOp(playerId, default, [], [], [], [],
            WriterOf(playerId, session), Building: claim)));
    }

    /// <summary>
    /// Changes the number of a guild's building, in the unit it is queued in (with its price): the check is the update
    /// (<see cref="GuildBuilding.ChangeAsync"/>); one that cannot be made refuses the unit whole with a <see cref="StorageConflictException"/>.
    /// </summary>
    public void ChangeGuildBuilding(uint playerId, GuildBuildingChange change, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(change);
        Enqueue(new Op(default, null, null, null, null, new StorageExpectOp(playerId, default, [], [], [], [],
            WriterOf(playerId, session), Rebuilt: change)));
    }

    /// <summary>
    /// A member's experience donation as one unit: <paramref name="charged"/>, the player as he is without the experience, and the guild's credit.
    /// The check is the update, under the guild row's lock: a donor who is no member, or a guild that cannot take all of it, refuses the unit whole
    /// with a <see cref="StorageConflictException"/>. As a trade, it does not skip a dead-lettered character: the consumer refuses it. Completes when
    /// it is committed; throws if it was refused. No I/O: safe in the tick.
    /// </summary>
    public Task DonateGuildExperienceAsync(PlayerData charged, GuildDonation donation, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(charged);
        ArgumentNullException.ThrowIfNull(donation);
        var writer = WriterOf(charged.Id, session);
        var expect = new StorageExpectOp(charged.Id, default, [], [], [], [], writer, Donation: donation);
        return EnqueueCommittedAsync(new Op(default, null, null,
        [
            new Op(default, charged.Clone(), null, null, null, writer, MoveScope.Current),
            new Op(default, null, null, null, null, expect),
        ], null), alone: true);
    }

    /// <summary>
    /// A change of a guild's money and the player's row with it (<paramref name="player"/> as he is after it), as one unit. The check is the update,
    /// under the guild row's lock (<see cref="GuildMoney.ApplyAsync"/>): a change that cannot be made refuses the unit whole with a
    /// <see cref="StorageConflictException"/>. Completes when it is committed; throws if it was refused. No I/O: safe in the tick.
    /// </summary>
    public Task MoveGuildMoneyAsync(PlayerData player, GuildMoney money, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(money);
        var writer = WriterOf(player.Id, session);
        var expect = new StorageExpectOp(player.Id, default, [], [], [], [], writer, Money: money);
        return EnqueueCommittedAsync(new Op(default, null, null,
        [
            new Op(default, player.Clone(), null, null, null, writer, MoveScope.Current),
            new Op(default, null, null, null, null, expect),
        ], null), alone: true);
    }

    /// <summary>
    /// A guild's share of a smith's fee, in the unit it is queued in (with the charge and the piece): it never refuses the unit
    /// (<see cref="GuildMoney.ApplyAsync"/>). No I/O: safe in the tick
    /// </summary>
    public void ShareGuildMoney(uint playerId, GuildMoney share, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(share);
        Enqueue(new Op(default, null, null, null, null, new StorageExpectOp(playerId, default, [], [], [], [], WriterOf(playerId, session), Money: share)));
    }

    /// <summary>
    /// Counts a wrong password of the storage with one atomic update of the row (two cores never overwrite each other's
    /// count) and completes when it is committed. At <paramref name="maxTries"/> the storage is locked until
    /// <paramref name="lockedUntil"/> and the count starts again. Returns whether this try locked it.
    /// </summary>
    public async Task<bool> CountWrongStorageTryAsync(Guid accountId, int maxTries, DateTime lockedUntil, uint playerId,
        PlayerSession? session)
    {
        var result = new WrongTryResult();
        await EnqueueCommittedAsync(new Op(default, null, null, null, null,
            new StorageTryOp(playerId, accountId, maxTries, lockedUntil, result, WriterOf(playerId, session))));
        return result.Locked;
    }

    /// <summary>
    /// Replaces the settings of the storage of the account (password hash, pages, wrong tries) and completes when it is
    /// committed; throws if it was refused. Wrong tries are counted this way, so that a restart does not forget them.
    /// </summary>
    public Task SaveStorageSettingsCommittedAsync(Guid accountId, StorageSettingsData settings, uint playerId,
        PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return EnqueueCommittedAsync(new Op(default, null, null, null, null,
            new StorageSettingsOp(playerId, accountId, settings, WriterOf(playerId, session))));
    }

    /// <summary>
    /// Replaces the player's quick slots with a copy of <paramref name="slots"/> (a null one is empty) and completes
    /// when it is committed; throws if it was refused. Call it outside a <see cref="BeginUnit"/>, once the character
    /// is committed: inside one it joins the unit, and a bar the database refuses would take the character with it.
    /// </summary>
    public Task SaveQuickSlotsCommittedAsync(uint playerId, IReadOnlyList<QuickSlotData?> slots,
        PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(slots);
        var rows = new List<QuickSlotRow>(slots.Count);
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i] is { } slot) rows.Add(new QuickSlotRow((byte)i, slot.Type, slot.Position));
        }

        return EnqueueCommittedAsync(new Op(default, null, null, null, null,
            new QuickSlotsOp(playerId, [.. rows], WriterOf(playerId, session))));
    }

    /// <summary>
    /// A session of the player loaded it from the database: its changes are written again, and the dead letters
    /// of its older sessions are forgotten (call it after <see cref="FlushAsync"/>, which discarded what they had queued)
    /// </summary>
    public void ForgetDeadLetter(uint playerId, long session = 0)
    {
        foreach (var key in _deadPlayers.Keys)
        {
            if (key.Item1 == playerId && key.Item2 <= session) _deadPlayers.TryRemove(key, out _);
        }
    }

    /// <summary>The latest session of each player of this core: who writes a change that has no session of its own</summary>
    internal void Register(PlayerSession session) =>
        _current.AddOrUpdate(session.PlayerId, session, (_, old) => old.Number > session.Number ? old : session);

    internal void Unregister(PlayerSession session) =>
        _current.TryRemove(new KeyValuePair<uint, PlayerSession>(session.PlayerId, session));

    /// <summary>Whether a session of the character is alive in this core (from its selection until its scope is disposed)</summary>
    internal bool IsInPlay(uint playerId) => _current.ContainsKey(playerId);

    /// <summary>
    /// The session is the latest of its character in this core and nothing of it was refused (dead letter, a later
    /// selection): a trade checks both sides with this before it changes anything. A session with no character
    /// (id 0, an entity of a test) has nothing to check.
    /// </summary>
    public bool IsCurrent(PlayerSession? session) =>
        session is not { IsBound: true } s ||
        _current.TryGetValue(s.PlayerId, out var current) && ReferenceEquals(current, s) &&
        !_deadPlayers.ContainsKey((s.PlayerId, s.Number));

    /// <summary>Takes new changes: false once the queue is stopping (shutdown) or its loop ended</summary>
    public bool Accepting => !_stopping && !_loop.IsCompleted;

    /// <summary>
    /// A trade between two characters as one unit (never split by a batch): the moved items, each with the session
    /// of its new owner, and the row of both characters, also of one that only gives. Unlike the single-change
    /// methods it does not skip a dead-lettered character: the consumer then refuses the whole unit and ends the
    /// session of the other character too (their memory has what the unit changed), so one side is never written
    /// without the other. Completes when it is committed; throws if it was refused. No I/O: safe in the tick.
    /// </summary>
    public Task QueueTradeAsync(IReadOnlyList<(ItemInstance Item, PlayerSession? Session)> items, PlayerData first,
        PlayerSession? firstSession, PlayerData second, PlayerSession? secondSession, MarketSale? sale = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        var ops = new List<Op>(items.Count + 2);
        foreach (var (item, session) in items)
        {
            if (item.IsKey) continue; // never a row
            if (item.Id == Guid.Empty) item.Id = Guid.NewGuid();
            ops.Add(new Op(ItemSave(item), null, null, null, null, WriterOf(item.PlayerId, session)));
        }

        ops.Add(new Op(default, first.Clone(), null, null, null, WriterOf(first.Id, firstSession), MoveScope.Current));
        ops.Add(new Op(default, second.Clone(), null, null, null, WriterOf(second.Id, secondSession), MoveScope.Current));
        if (sale is not null) ops.Add(new Op(default, null, null, null, null, new MarketSaleOp(first.Id, sale, WriterOf(first.Id, firstSession))));
        return EnqueueCommittedAsync(new Op(default, null, null, ops.ToArray(), null), alone: true);
    }

    /// <summary>
    /// The session that writes: the one given, else none, which is session 0 and only passes for a character never selected.
    /// A write that has no session of its own (a staff command that gives an item to a player online here) names
    /// <see cref="LatestHere"/> explicitly.
    /// </summary>
    private static PlayerSession? WriterOf(uint playerId, PlayerSession? session) =>
        session is { PlayerId: not 0 } ? session : null;

    /// <summary>
    /// The latest session of the character in this core, or null: a character that is offline, or online on another core, has none here,
    /// and a write that names null is session 0, refused by the database for any character that was ever selected
    /// </summary>
    public PlayerSession? LatestHere(uint playerId) =>
        playerId != 0 && _current.TryGetValue(playerId, out var current) ? current : null;

    private static (uint Id, long Number) KeyOf(PlayerSession? session, uint playerId) =>
        session is null ? (playerId, 0) : (session.PlayerId, session.Number);

    /// <summary>
    /// Forgets the unit of the flow that calls: for work that outlives it (a logout started inside a unit would
    /// otherwise join a unit that is closed by then, and be lost)
    /// </summary>
    public void DetachUnit() => _unit.Value = null;

    /// <summary>Completes when everything enqueued before the call is committed (or the queue was killed)</summary>
    public Task FlushAsync()
    {
        if (Pending == 0 || _loop.IsCompleted)
        {
            return Task.CompletedTask;
        }

        var flush = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_channel.Writer.TryWrite(new Op(default, null, flush, null, null)))
        {
            return Task.CompletedTask; // stopped: nothing more will be committed
        }

        return Task.WhenAny(flush.Task, _loop);
    }
#pragma warning restore VSTHRD003

    private void Enqueue(in Op op)
    {
        if (_unit.Value is { } unit)
        {
            unit.Add(op);
            return;
        }

        Write(op, 1);
    }

    private void Write(in Op op, int changes)
    {
        var pending = Interlocked.Add(ref _pending, changes);
        Sample(pending, changes);
        if (!_channel.Writer.TryWrite(op))
        {
            Interlocked.Add(ref _pending, -changes);
            _logger.LogCritical("Write-behind already stopped: {Changes} changes were not saved", changes);
            return;
        }

        // ponytail: only a warning; refuse logins and trades above a pending limit if the database falls behind
        if (pending / PENDING_WARNING != (pending - changes) / PENDING_WARNING)
        {
            _logger.LogWarning("Write-behind is {Pending} changes behind the database", pending);
        }
    }

    private static int Count(in Op op) => op.Unit?.Length ?? 1;

    private async Task RunAsync(CancellationToken token)
    {
        var reader = _channel.Reader;
        try
        {
            while (await reader.WaitToReadAsync(token))
            {
                _maybeLanded = false;
                var count = 0;
                while (count < MAX_BATCH && reader.TryRead(out var op))
                {
                    if (op.Flush is not null)
                    {
                        _flushes.Add(op.Flush);
                        continue;
                    }

                    count += Count(op);
                    if (IsDead(op))
                    {
                        await DiscardAsync(op);
                        continue;
                    }

                    _batch.Add(op);
                }

                var started = Stopwatch.GetTimestamp();
                await WriteWithRetryAsync(token);
                // No await between the commit and these: a batch is either committed and counted or neither
                BatchMs.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                Interlocked.Add(ref _committed, count);
                Interlocked.Add(ref _pending, -count);
                foreach (var op in _batch)
                {
                    op.Done?.TrySetResult(); // no-op for the dead-lettered ones, already failed
                }

                foreach (var flush in _flushes)
                {
                    flush.TrySetResult();
                }

                _batch.Clear();
                _flushes.Clear();
                CheckLag(); // counted and cleared: what is left waiting is what is late
            }

            await DrainAggregatesAsync(); // stopping: the channel is complete and empty
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            // killed: what was not committed is lost, the open transaction rolls back
            FailUncommitted(reader);
        }
    }

    /// <summary>
    /// Killed: a change whose Done is not set yet was not committed (each commit sets it at once, also unit by
    /// unit), so its caller can undo it for sure instead of guessing whether the row was written (S1-102)
    /// </summary>
    private void FailUncommitted(ChannelReader<Op> reader)
    {
        foreach (var op in _batch)
        {
            op.Done?.TrySetException(Stopped());
        }

        while (reader.TryRead(out var op))
        {
            op.Done?.TrySetException(Stopped());
        }

        static WriteBehindStoppedException Stopped() => new("Write-behind stopped before the change was committed");
    }

    /// <summary>
    /// The whole batch up to 5 times; then, while the database answers <c>SELECT 1</c>, each unit alone, and a
    /// unit that still fails is a dead letter; while it does not answer, the batch waits (nobody disconnected).
    /// </summary>
    private async Task WriteWithRetryAsync(CancellationToken token)
    {
        for (var attempt = 1;; attempt++)
        {
            try
            {
                await WriteBatchAsync(_batch, token);
                FinishRefused();
                return;
            }
            catch (Exception e) when (!token.IsCancellationRequested)
            {
                _maybeLanded |= _commitStarted;
                RetryCounter.Add(1);
                CheckLag(); // a batch that does not go through for long says so while it is stuck
                _logger.LogError(e, "Write-behind batch of {Items} items and {Players} players failed (attempt {Attempt})",
                    _changes.Items.Count, _changes.Players.Count, attempt);
                // a cell taken twice cannot be written by trying again: the units go alone at once, and the one that took it is refused
                if (IsCellTakenTwice(e) || (attempt >= MAX_ATTEMPTS && await DatabaseAnswersAsync(token)))
                {
                    await WriteUnitsAloneAsync(token);
                    return;
                }

                await Task.Delay(Delay(attempt), token);
            }
        }
    }

    /// <summary>One line when the oldest change has waited longer than <see cref="LagLimit"/>, one when the queue is back under it (not on every batch)</summary>
    private void CheckLag()
    {
        if (LagLimit <= TimeSpan.Zero) return;
        var wait = OldestWait;
        if (wait > LagLimit && !_lagging)
        {
            _lagging = true;
            _logger.LogWarning("Write-behind is late: the oldest of {Pending} waiting changes is {Seconds:F0} s old (limit {Limit:F0} s); the database is slow or down", Pending, wait.TotalSeconds, LagLimit.TotalSeconds);
        }
        else if (wait <= LagLimit && _lagging)
        {
            _lagging = false;
            _logger.LogInformation("Write-behind caught up: the oldest waiting change is {Seconds:F1} s old", wait.TotalSeconds);
        }
    }

    private TimeSpan Delay(int attempt) =>
        TimeSpan.FromTicks(Math.Min(MaxDelay.Ticks, RetryBaseDelay.Ticks << Math.Min(attempt - 1, 10)));

    /// <summary>
    /// Each unit alone, up to 3 times with a short wait (a passing timeout disconnects nobody); a constraint or
    /// trigger error (<see cref="DbUpdateException"/>) at once. Then, if the database answers, a dead letter.
    /// </summary>
    private async Task WriteUnitsAloneAsync(CancellationToken token)
    {
        foreach (var unit in _batch)
        {
            if (IsDead(unit))
            {
                await DiscardAsync(unit); // a unit before it in this batch was dead-lettered
                continue;
            }

            _single[0] = unit;
            for (var attempt = 1;; attempt++)
            {
                try
                {
                    await WriteBatchAsync(_single, token);
                    FinishRefused();
                    unit.Done?.TrySetResult(); // committed: a kill before the rest of the batch must not fail it
                    break;
                }
                catch (Exception e) when (!token.IsCancellationRequested)
                {
                    _maybeLanded |= _commitStarted;
                    if (e is not DbUpdateException && attempt <= AloneDelays.Length)
                    {
                        await Task.Delay(RetryBaseDelay * AloneDelays[attempt - 1], token);
                        continue;
                    }

                    if (IsCellTakenTwice(e) && HasStorageExpectations(unit))
                    {
                        // two processes met in one storage cell (the lock of the account had run out): this unit lost, as the
                        // check before the write would have said. Its session goes on; the window reopens from the database.
                        _logger.LogWarning("Write-behind refused a storage unit: another unit has its cell");
                        unit.Done?.TrySetException(new StorageConflictException());
                        break;
                    }

                    if (e is DbUpdateException || await DatabaseAnswersAsync(token))
                    {
                        DeadLetter(e);
                        unit.Done?.TrySetException(new DeadLetterException(
                            "The database refused this change (write-behind dead letter)", e));
                        break;
                    }

                    _logger.LogError(e, "Write-behind: the database does not answer, waiting");
                    await Task.Delay(Delay(MAX_ATTEMPTS + attempt), token);
                }
            }
        }
    }

    /// <summary>A change of a dead-lettered player (also an item it owns or deletes)</summary>
    private bool IsDead(in Op op)
    {
        if (op.Unit is not null)
        {
            foreach (var inner in op.Unit)
            {
                if (IsDead(inner)) return true;
            }

            return false;
        }

        return _deadPlayers.ContainsKey(KeyOf(op));
    }

    /// <summary>The character and session number that wrote this change (not a unit)</summary>
    private static (uint Id, long Number) KeyOf(in Op op) => op.Row switch
    {
        PlayerSession session => KeyOf(session, 0),
        AffectsOp affects => KeyOf(affects.Session, affects.PlayerId),
        SkillOp skill => KeyOf(skill.Session, skill.Skill.PlayerId),
        QuickSlotsOp quickSlots => KeyOf(quickSlots.Session, quickSlots.PlayerId),
        ShopPricesOp prices => KeyOf(prices.Session, prices.PlayerId),
        QuestOp quest => KeyOf(quest.Session, quest.PlayerId),
        StorageItemOp storage => KeyOf(storage.Session, storage.PlayerId),
        StorageSettingsOp settings => KeyOf(settings.Session, settings.PlayerId),
        StorageExpectOp expect => KeyOf(expect.Session, expect.PlayerId),
        StorageTryOp attempt => KeyOf(attempt.Session, attempt.PlayerId),
        MarketInsertOp insert => KeyOf(insert.Session, insert.PlayerId),
        MarketSealOp seal => KeyOf(seal.Session, seal.PlayerId),
        MarketBalanceOp balance => KeyOf(balance.Session, balance.PlayerId),
        MarketSaleOp sale => KeyOf(sale.Session, sale.PlayerId),
        GuildFoundingOp founding => KeyOf(founding.Session, founding.LeaderId),
        _ => KeyOf(null, op.Player?.Id ?? op.Item.PlayerId),
    };

    private static void CollectKeys(in Op op, List<(uint Id, long Number)> keys)
    {
        if (op.Unit is not null)
        {
            foreach (var inner in op.Unit) CollectKeys(inner, keys);
            return;
        }

        var key = KeyOf(op);
        if (key.Id != 0 && !keys.Contains(key)) keys.Add(key);
    }

    /// <summary>
    /// Drops a change queued by a player before its dead letter: memory has the refused change in it, so writing
    /// later changes would apply them on top of a database without it (the item stays and the gold comes too).
    /// The other players of a unit (a trade) are dead-lettered with it.
    /// </summary>
    private async Task DiscardAsync(Op op)
    {
        _changes.Clear();
        _changes.Add(op);
        _logger.LogError("Write-behind: discarded {Changes} queued changes of a dead-lettered player", Count(op));

        // Like a written batch: a unit is cached before it is committed (ItemExtensions.SetAsync), so its entries
        // can be ahead of the database. Gone before the disconnect, the next login reads the database.
        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            if (scope.ServiceProvider.GetService<ICacheManager>()?.Server is { } cache)
            {
                await EvictAsync(cache, _changes.Items.Keys, _changes.Players.Values);
            }
        }

        Report();
        // After a lost commit of this batch the earlier change may be in the database: not known, so not "refused"
        op.Done?.TrySetException(_maybeLanded
            ? new WriteOutcomeUnknownException(
                "Discarded after a commit that may have landed: not known whether this change was written")
            : new DeadLetterException(
                "Discarded: a change of this player was refused before (write-behind dead letter)"));
    }

    private async Task<bool> DatabaseAnswersAsync(CancellationToken token)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            await db.Database.ExecuteSqlRawAsync("SELECT 1", timeout.Token);
            return true;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>
    /// Drops a unit the database refuses while it answers, so it does not stop everybody's saves. Logged with
    /// the changes (ids, vnums, counts, gold; nothing secret); its players are disconnected and nothing more of
    /// their session is written (<see cref="SavePlayer"/>, and the consumer discards what they had queued).
    /// </summary>
    private void DeadLetter(Exception error)
    {
        var (items, players, affects, skills, quickSlots) = _changes;
        Interlocked.Increment(ref _deadLettered);
        DeadLetterCounter.Add(1);
        _logger.LogError(error, "Write-behind dead letter, not written: {Changes}",
            string.Join("; ", items.Values.Select(x => x.ToString())
                .Concat(players.Values.Select(x =>
                    $"player {x.Id} gold {x.Gold} level {x.Level} exp {x.Experience} at {x.PositionX},{x.PositionY}"))
                .Concat(affects.Select(x => $"player {x.Key} affects {string.Join(",", x.Value.Select(a => a.Type))}"))
                .Concat(skills.Values.Select(x => $"player {x.PlayerId} skill {x.SkillId} level {x.Level}"))
                .Concat(quickSlots.Select(x => $"player {x.Key} quick slots {x.Value.Rows.Length}"))
                .Concat(_changes.ShopPrices.Select(x => $"player {x.Key} shop prices {x.Value.Rows.Length}"))
                .Concat(_changes.Quests.Values.Select(x =>
                    $"player {x.PlayerId} quest {x.Data.QuestId} state {x.Data.State} flags {x.Data.Flags.Count}"))));
        Report();
    }

    /// <summary>Marks the players of these changes dead-lettered and has them disconnected (once each)</summary>
    private void Report()
    {
        foreach (var (pid, session) in _changes.Sessions.ToArray())
        {
            if (pid == 0 || !_deadPlayers.TryAdd((pid, session), 0))
            {
                continue;
            }

            RaiseSafely(PlayerDeadLettered, pid, session);
        }
    }

    private void RaiseSafely(Action<uint, long>? handlers, uint playerId, long session)
    {
        try
        {
            handlers?.Invoke(playerId, session);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Write-behind: disconnecting player {PlayerId} failed", playerId);
        }
    }

    /// <summary>
    /// The only session check, at the start of the transaction: the rows of the batch's characters are locked by an
    /// update that changes nothing (a core that selects the character waits for this commit, and one that
    /// selected it before is seen), then their session numbers are read. A unit with a change of an older session is
    /// refused whole and taken out of <see cref="_changes"/>, before anything is coalesced; the rest goes on.
    /// </summary>
    private async Task<bool> RefuseStaleAsync(GameDbContext db, IReadOnlyList<Op> ops, CancellationToken token)
    {
        _checkIds.Clear();
        foreach (var (id, _) in _changes.Sessions)
        {
            if (id != 0) _checkIds.Add(id);
        }

        if (_checkIds.Count == 0) return false;

        _checkIds.Sort(); // the same lock order in every core
        var last = 0;
        for (var i = 1; i < _checkIds.Count; i++)
        {
            if (_checkIds[i] != _checkIds[last]) _checkIds[++last] = _checkIds[i];
        }

        _checkIds.RemoveRange(last + 1, _checkIds.Count - last - 1);
        await db.Players.Where(x => _checkIds.Contains(x.Id))
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.SessionNumber, p => p.SessionNumber), token);
        _dbNumbers.Clear();
        foreach (var row in await db.Players.AsNoTracking().Where(x => _checkIds.Contains(x.Id))
                     .Select(x => new { x.Id, x.SessionNumber }).ToListAsync(token))
        {
            _dbNumbers[row.Id] = row.SessionNumber;
        }

        _valid.Clear();
        _refusedKeys.Clear();
        foreach (var op in ops)
        {
            // A later change of a character of a refused unit is refused too: its memory already has what the
            // unit changed, so writing it would put a state that was never reached in the database.
            if (IsStale(op) || HasKeyIn(op, _refusedKeys))
            {
                _refused.Add(op);
                CollectKeys(op, _refusedKeys);
            }
            else
            {
                _valid.Add(op);
            }
        }

        if (_refused.Count == 0) return false;

        _changes.Clear();
        foreach (var op in _valid) _changes.Add(op);
        return true;
    }

    private static bool HasKeyIn(in Op op, List<(uint Id, long Number)> keys)
    {
        if (keys.Count == 0) return false;
        if (op.Unit is not null)
        {
            foreach (var inner in op.Unit)
            {
                if (HasKeyIn(inner, keys)) return true;
            }

            return false;
        }

        return keys.Contains(KeyOf(op));
    }

    /// <summary>
    /// A character that has no row (deleted) has no session: what a core still holds of it is stale, and refused like
    /// the writes of an older session (otherwise its items would fail on the foreign key until the dead letter)
    /// </summary>
    private bool IsStale(in Op op)
    {
        if (op.Unit is not null)
        {
            foreach (var inner in op.Unit)
            {
                if (IsStale(inner)) return true;
            }

            return false;
        }

        var (id, number) = KeyOf(op);
        return id != 0 && (!_dbNumbers.TryGetValue(id, out var current) || current != number);
    }

    /// <summary>
    /// Ends the units <see cref="RefuseStaleAsync"/> refused: a warning with the player and both numbers, the
    /// counter, the session that is behind told to leave (the others of the unit as dead letters: memory has a
    /// change that is not written), and the callers that wait told. If an earlier attempt of the batch may have
    /// committed, it is not known whether the change was written: <see cref="WriteOutcomeUnknownException"/>.
    /// </summary>
    private void FinishRefused()
    {
        FinishConflicts();
        foreach (var op in _refused)
        {
            Interlocked.Increment(ref _staleRefused);
            StaleSessionCounter.Add(1);
            _keys.Clear();
            CollectKeys(op, _keys);
            foreach (var (id, number) in _keys)
            {
                var stale = id != 0 && (!_dbNumbers.TryGetValue(id, out var current) || current != number);
                if (stale)
                {
                    _dbNumbers.TryGetValue(id, out current); // 0 for a character that has no row
                    _logger.LogWarning(
                        "Write-behind refused a write of player {PlayerId}: session {Session}, the database is at session {Current}",
                        id, number, current);
                }

                if (_deadPlayers.TryAdd((id, number), 0))
                {
                    RaiseSafely(stale ? SessionSuperseded : PlayerDeadLettered, id, number);
                }
            }

            op.Done?.TrySetException(_maybeLanded
                ? new WriteOutcomeUnknownException(
                    "The connection was lost while committing and the player's session changed: not known whether this was written")
                : new DeadLetterException("Refused: a later session of this player selected the character"));
        }

        _refused.Clear();
    }

    private async Task WriteBatchAsync(IReadOnlyList<Op> ops, CancellationToken token)
    {
        _commitStarted = false;
        _conflicts.Clear();
        _refused.Clear();
        _changes.Clear();
        foreach (var op in ops)
        {
            _changes.Add(op);
        }

        var (items, players, affects, skills, quickSlots) = _changes;
        if (_changes.IsEmpty)
        {
            return;
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var cache = scope.ServiceProvider.GetService<ICacheManager>()?.Server;

        // Before the transaction, so a crash between the commit and the cache update leaves a miss (read from
        // the database), never a cached value older or newer than the database. Also what is refused below.
        if (cache is not null)
        {
            await EvictAsync(cache, items.Keys, players.Values);
        }

        await using (var tx = await db.Database.BeginTransactionAsync(token))
        {
            await LockGuildsAsync(db, ops, token); // first: RefuseStaleAsync locks the players
            var stale = await RefuseStaleAsync(db, ops, token);
            var conflicted = await RefuseConflictsAsync(db, ops, token);
            if ((stale || conflicted) && _changes.IsEmpty)
            {
                return; // all refused: nothing to write, the transaction ends with its lock
            }

            _deleteIds.Clear();
            _saveIds.Clear();
            foreach (var (id, op) in items)
            {
                (op.Delete ? _deleteIds : _saveIds).Add(id);
            }

            _playerIds.Clear();
            _playerIds.AddRange(players.Keys);

            var movedAt = DateTime.UtcNow;
            await LoadPriorItemsAsync(db, token);
            if (LogMovements) await LoadPriorStorageAsync(db, token);
            if (LogMovements) await LoadPriorMarketAsync(db, token);
            if (LogMovements) LogItemMovements(db, movedAt);

            if (_deleteIds.Count > 0)
            {
                await db.Items.Where(x => _deleteIds.Contains(x.Id)).ExecuteDeleteAsync(token);
            }

            if (_saveIds.Count > 0)
            {
                var existing = _priorItems; // read before the deletes: the saved ids are not among them
                var now = DateTime.UtcNow;
                foreach (var id in _saveIds)
                {
                    var op = items[id];
                    var entity = new Item
                    {
                        Id = id,
                        PlayerId = op.PlayerId,
                        ItemId = op.ItemId, // also updated: refining changes the vnum of the same instance
                        Window = (byte)op.Window,
                        Position = op.Position,
                        Count = op.Count,
                        Bound = op.Bound,
                        Socket0 = op.Sockets[0],
                        Socket1 = op.Sockets[1],
                        Socket2 = op.Sockets[2],
                        AttrType0 = op.Attributes[0].Type,
                        AttrValue0 = op.Attributes[0].Value,
                        AttrType1 = op.Attributes[1].Type,
                        AttrValue1 = op.Attributes[1].Value,
                        AttrType2 = op.Attributes[2].Type,
                        AttrValue2 = op.Attributes[2].Value,
                        AttrType3 = op.Attributes[3].Type,
                        AttrValue3 = op.Attributes[3].Value,
                        AttrType4 = op.Attributes[4].Type,
                        AttrValue4 = op.Attributes[4].Value,
                        AttrType5 = op.Attributes[5].Type,
                        AttrValue5 = op.Attributes[5].Value,
                        AttrType6 = op.Attributes[6].Type,
                        AttrValue6 = op.Attributes[6].Value,
                        CreatedAt = now,
                        UpdatedAt = now,
                    };
                    if (existing.ContainsKey(id))
                    {
                        var entry = db.Items.Attach(entity);
                        entry.State = EntityState.Modified;
                        entry.Property(x => x.CreatedAt).IsModified = false;
                    }
                    else
                    {
#pragma warning disable VSTHRD103 // use async overload - no because efcore
                        db.Items.Add(entity);
#pragma warning restore VSTHRD103
                    }
                }
            }

            if (_playerIds.Count > 0)
            {
                var entities = await db.Players.Where(x => _playerIds.Contains(x.Id)).ToListAsync(token);
                _priorGold.Clear();
                foreach (var entity in entities) _priorGold[entity.Id] = entity.Gold;
                foreach (var entity in entities)
                {
                    DbPlayerRepository.CopyTo(players[entity.Id], entity);
                }
                if (LogMovements) LogYangMovements(db, movedAt);
            }

            if (affects.Count > 0)
            {
                // the whole set of each player: what is not in it any more (expired, used up, removed) goes
                _affectPlayerIds.Clear();
                _affectPlayerIds.AddRange(affects.Keys);
                await db.PlayerAffects.Where(x => _affectPlayerIds.Contains(x.PlayerId)).ExecuteDeleteAsync(token);
                foreach (var (playerId, rows) in affects)
                {
                    foreach (var row in rows)
                    {
#pragma warning disable VSTHRD103 // use async overload - no because efcore
                        db.PlayerAffects.Add(new PlayerAffect
                        {
                            PlayerId = playerId, Type = row.Type, ApplyOn = row.ApplyOn, Value = row.Value,
                            Flag = row.Flag, Duration = row.Duration, SpCost = row.SpCost,
                        });
#pragma warning restore VSTHRD103
                    }
                }
            }

            if (quickSlots.Count > 0)
            {
                _quickPlayerIds.Clear();
                _quickPlayerIds.AddRange(quickSlots.Keys);
                await db.PlayerQuickSlots.Where(x => _quickPlayerIds.Contains(x.PlayerId)).ExecuteDeleteAsync(token);
                foreach (var (playerId, op) in quickSlots)
                {
                    foreach (var row in op.Rows)
                    {
#pragma warning disable VSTHRD103 // use async overload - no because efcore
                        db.PlayerQuickSlots.Add(new PlayerQuickSlot
                        {
                            PlayerId = playerId, Slot = row.Slot, Type = row.Type, Value = row.Value,
                        });
#pragma warning restore VSTHRD103
                    }
                }
            }

            if (_changes.ShopPrices.Count > 0)
            {
                var owners = _changes.ShopPrices.Keys.ToList();
                await db.PlayerShopPrices.Where(x => owners.Contains(x.PlayerId)).ExecuteDeleteAsync(token);
                foreach (var (playerId, op) in _changes.ShopPrices)
                {
                    db.PlayerShopPrices.AddRange(op.Rows.Select((x, i) => new PlayerShopPrice { PlayerId = playerId, ItemId = x.ItemId, Place = (byte)i, Price = x.Price }));
                }
            }

            if (skills.Count > 0)
            {
                // upsert by player and skill
                var skillPlayers = skills.Keys.Select(x => x.Item1).Distinct().ToList();
                // no unique index on (player, skill): a repeated row keeps the first
                var rows = new Dictionary<(uint, ESkill), PlayerSkill>();
                foreach (var row in await db.PlayerSkills.Where(x => skillPlayers.Contains(x.PlayerId)).ToListAsync(token))
                {
                    rows.TryAdd((row.PlayerId, (ESkill)row.SkillId), row);
                }

                var now = DateTime.UtcNow;
                foreach (var (key, skill) in skills)
                {
                    if (rows.TryGetValue(key, out var row))
                    {
                        (row.Level, row.MasterType, row.NextReadTime, row.ReadsRequired, row.GrandMasterReads, row.UpdatedAt) =
                            ((byte)skill.Level, skill.MasterType, skill.NextReadTime, skill.ReadsRequired,
                                skill.GrandMasterReads, now);
                        continue;
                    }

#pragma warning disable VSTHRD103 // use async overload - no because efcore
                    db.PlayerSkills.Add(new PlayerSkill
                    {
                        Id = Guid.NewGuid(), PlayerId = skill.PlayerId, SkillId = (uint)skill.SkillId,
                        MasterType = skill.MasterType, Level = (byte)skill.Level, NextReadTime = skill.NextReadTime,
                        ReadsRequired = skill.ReadsRequired, GrandMasterReads = skill.GrandMasterReads,
                        CreatedAt = now, UpdatedAt = now,
                    });
#pragma warning restore VSTHRD103
                }
            }

            if (_changes.Quests.Count > 0)
            {
                await WriteQuestsAsync(db, _changes.Quests, token);
            }

            foreach (var flag in _changes.Flags.Values)
            {
                var rows = flag.Set
                    ? await db.GameFlags.Where(x => x.Name == flag.Name).ExecuteUpdateAsync(x => x.SetProperty(p => p.Value, flag.Value), token)
                    : await db.GameFlags.Where(x => x.Name == flag.Name).ExecuteUpdateAsync(x => x.SetProperty(p => p.Value,
                        p => p.Value + flag.Value > GameFlag.MaxValue ? GameFlag.MaxValue : p.Value + flag.Value < -GameFlag.MaxValue ? -GameFlag.MaxValue : p.Value + flag.Value), token);
                if (rows == 0)
                {
#pragma warning disable VSTHRD103 // use async overload - no because efcore
                    db.GameFlags.Add(new GameFlag { Name = flag.Name, Value = flag.Value });
#pragma warning restore VSTHRD103
                }
            }

            foreach (var points in _changes.PairPoints.Values)
            {
                await db.Marriages.Where(x => x.Id == points.RowId).ExecuteUpdateAsync(s => s.SetProperty(x => x.FightUnits, points.Units)
                    .SetProperty(x => x.FightDay, points.Day).SetProperty(x => x.FightDayUnits, points.DayUnits), token);
            }

            if (_changes.StorageItems.Count > 0 || _changes.StorageSettings.Count > 0 || _changes.StorageTries.Count > 0)
            {
                await WriteStorageAsync(db, _changes, token);
            }

            if (_changes.MarketSeq.Count > 0)
            {
                await WriteMarketAsync(db, _changes, token);
            }

            foreach (var founding in _changes.Foundings)
            {
#pragma warning disable VSTHRD103 // use async overload - no because efcore
                db.GuildMembers.Add(new GuildMember
                {
                    GuildId = founding.GuildId, PlayerId = founding.LeaderId, RankPosition = 1, IsLeader = true,
                });
#pragma warning restore VSTHRD103
                await db.Players.Where(x => x.Id == founding.LeaderId)
                    .ExecuteUpdateAsync(x => x.SetProperty(p => p.GuildId, founding.GuildId), token);
            }

            if (LogMovements) EmitAggregates(db, movedAt);

            // A new context per batch: a failed batch leaves no Added entity behind for the next one
            await db.SaveChangesAsync(token);
            _commitStarted = true;
            await tx.CommitAsync(CancellationToken.None); // once committing, commit: the counters follow it
            CommitAggregates();
            if (LogMovements) FlushEconomy();
        }

        if (cache is not null)
        {
            // Best effort: the database is the truth, a cache failure never retries nor undoes the batch
            foreach (var id in _saveIds)
            {
                var op = items[id];
                await BestEffortAsync(() => cache.SetAsync("item:" + id, new ItemInstance
                {
                    Id = id, PlayerId = op.PlayerId, ItemId = op.ItemId, Window = op.Window,
                    Position = op.Position, Count = op.Count, Sockets = [.. op.Sockets],
                    Attributes = [.. op.Attributes], Bound = op.Bound
                }));
            }

            foreach (var player in players.Values)
            {
                await BestEffortAsync(() => cache.SetAsync(PlayerKey(player), player));
                await BestEffortAsync(() => cache.SetAsync(AccountSlotKey(player), player));
            }
        }
    }

    /// <summary>The storage rows of a batch: the last change of each item wins, a delete removes the row</summary>
    private static async Task WriteStorageAsync(GameDbContext db, Changes changes, CancellationToken token)
    {
        var now = DateTime.UtcNow;
        var deletes = new List<Guid>();
        var saves = new List<StorageItemOp>();
        foreach (var op in changes.StorageItems.Values)
        {
            if (op.Delete) deletes.Add(op.Id);
            else saves.Add(op);
        }

        if (deletes.Count > 0)
        {
            await db.StorageItems.Where(x => deletes.Contains(x.Id)).ExecuteDeleteAsync(token);
        }

        if (saves.Count > 0)
        {
            var ids = saves.Select(x => x.Id).ToList();
            var existing = await db.StorageItems.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.CreatedAt })
                .ToDictionaryAsync(x => x.Id, x => x.CreatedAt, token);
            foreach (var op in saves)
            {
                var entity = new StorageItem
                {
                    Id = op.Id, AccountId = op.AccountId, Position = op.Position, ItemId = op.ItemId, Count = op.Count,
                    Socket0 = op.Sockets[0], Socket1 = op.Sockets[1], Socket2 = op.Sockets[2],
                    AttrType0 = op.Attributes[0].Type, AttrValue0 = op.Attributes[0].Value,
                    AttrType1 = op.Attributes[1].Type, AttrValue1 = op.Attributes[1].Value,
                    AttrType2 = op.Attributes[2].Type, AttrValue2 = op.Attributes[2].Value,
                    AttrType3 = op.Attributes[3].Type, AttrValue3 = op.Attributes[3].Value,
                    AttrType4 = op.Attributes[4].Type, AttrValue4 = op.Attributes[4].Value,
                    AttrType5 = op.Attributes[5].Type, AttrValue5 = op.Attributes[5].Value,
                    AttrType6 = op.Attributes[6].Type, AttrValue6 = op.Attributes[6].Value,
                    CreatedAt = now, UpdatedAt = now,
                };
                if (existing.TryGetValue(op.Id, out var created))
                {
                    entity.CreatedAt = created;
                    db.StorageItems.Update(entity);
                }
                else
                {
#pragma warning disable VSTHRD103 // use async overload - no because efcore
                    db.StorageItems.Add(entity);
#pragma warning restore VSTHRD103
                }
            }
        }

        if (changes.StorageSettings.Count > 0)
        {
            var accounts = changes.StorageSettings.Keys.ToList();
            var rows = await db.AccountStorages.Where(x => accounts.Contains(x.AccountId))
                .ToDictionaryAsync(x => x.AccountId, token);
            foreach (var (accountId, op) in changes.StorageSettings)
            {
                if (!rows.TryGetValue(accountId, out var row))
                {
                    row = new AccountStorage { AccountId = accountId };
#pragma warning disable VSTHRD103 // use async overload - no because efcore
                    db.AccountStorages.Add(row);
#pragma warning restore VSTHRD103
                }

                (row.PasswordHash, row.Pages, row.FailedTries, row.LockedUntil, row.Paid, row.UpdatedAt) =
                    (op.Data.PasswordHash, op.Data.Pages, op.Data.FailedTries, op.Data.LockedUntil, op.Data.Paid, now);
            }
        }

        if (changes.StorageTries.Count > 0) await CountStorageTriesAsync(db, changes.StorageTries, token);
    }

    /// <summary>
    /// Writes the quest states of a batch: one read of the rows of those quests, then the difference (new rows, changed
    /// state and flags, flags that are gone, rows of a quest with nothing left, and the rows of older ids that a quest
    /// replaces). EF sends the changes in a few statements, however many quests the batch has.
    /// </summary>
    private static async Task WriteQuestsAsync(GameDbContext db, Dictionary<(uint, string), QuestOp> quests,
        CancellationToken token)
    {
        var players = quests.Keys.Select(x => x.Item1).Distinct().ToList();
        // the quests of the batch and the older ids they replace, not all that the players have: a counted kill saves one quest of many
        var ids = quests.SelectMany(x => (x.Value.Data.Replaces ?? []).Append(x.Key.Item2)).Distinct().ToList();
        var rows = (await db.PlayerQuests.Include(x => x.Flags).Where(x => players.Contains(x.PlayerId) && ids.Contains(x.QuestId))
            .ToListAsync(token)).ToDictionary(x => (x.PlayerId, x.QuestId));
        // a write to an old id that the renamed quest takes the place of in this same batch: the new one is what stays, whichever came first
        var replaced = quests.SelectMany(x => (x.Value.Data.Replaces ?? []).Select(old => (x.Key.Item1, old))).ToHashSet();
        foreach (var ((playerId, questId), op) in quests)
        {
            if (replaced.Contains((playerId, questId))) continue;
            var data = op.Data;
            foreach (var old in data.Replaces ?? [])
            {
                if (rows.Remove((playerId, old), out var oldRow)) db.PlayerQuests.Remove(oldRow);
            }

            rows.TryGetValue((playerId, questId), out var row);
            if (data.State.Length == 0 && data.Flags.Count == 0)
            {
                if (row is not null) db.PlayerQuests.Remove(row);
                continue;
            }

            if (row is null)
            {
                row = new PlayerQuest { PlayerId = playerId, QuestId = questId };
#pragma warning disable VSTHRD103 // use async overload - no because efcore
                db.PlayerQuests.Add(row);
#pragma warning restore VSTHRD103
            }

            row.State = data.State;
            foreach (var gone in row.Flags.Where(x => !data.Flags.Any(f => f.Key == x.Name)).ToList())
            {
                row.Flags.Remove(gone);
                db.PlayerQuestFlags.Remove(gone);
            }

            foreach (var (name, value) in data.Flags)
            {
                var flag = row.Flags.FirstOrDefault(x => x.Name == name);
                if (flag is null)
                {
                    row.Flags.Add(new PlayerQuestFlag { PlayerId = playerId, QuestId = questId, Name = name, Value = value });
                }
                else
                {
                    flag.Value = value;
                }
            }
        }
    }

    private async Task EvictAsync(IRedisStore cache, IEnumerable<Guid> items, IEnumerable<PlayerData> players)
    {
        foreach (var id in items)
        {
            await BestEffortAsync(() => cache.DelAsync("item:" + id));
        }

        foreach (var player in players)
        {
            await BestEffortAsync(() => cache.DelAsync(PlayerKey(player)));
            await BestEffortAsync(() => cache.DelAsync(AccountSlotKey(player)));
        }
    }

    /// <summary>Takes the call, not its task: a store that throws at the call, before any task exists, is caught too</summary>
    private async Task BestEffortAsync<T>(Func<ValueTask<T>> cacheCall)
    {
        try
        {
            await cacheCall();
        }
        catch (Exception e)
        {
            // ponytail: one warning per key; a cache outage logs a lot, add a rate limit if it ever matters
            _logger.LogWarning(e, "Write-behind: cache update failed, the database is unaffected");
        }
    }

    // Same keys as Game.Caching.CachePlayerRepository
    private static string PlayerKey(PlayerData player) => $"player:{player.Id}";
    private static string AccountSlotKey(PlayerData player) => $"players:{player.AccountId}:{player.Slot}";

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// How long <see cref="StopAsync"/> waits for the drain, counted from its own start. The token the host passes is NOT used for
    /// this: the queue stops last, so by then another service may have used up the whole of the host's time and the token
    /// arrives cancelled. Past the limit what is left is lost (logged). Zero kills at once.
    /// </summary>
    public TimeSpan StopLimit { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Changes that the last <see cref="StopAsync"/> left unwritten when its time ended</summary>
    internal long NotWritten { get; private set; }

    /// <summary>Drains the queue for at most <see cref="StopLimit"/>; the token is ignored on purpose, see there</summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _stopping = true;
        Interlocked.CompareExchange(ref _live, null, this); // the gauges must not keep a disposed queue alive
        _channel.Writer.TryComplete();
        var before = Committed;
        NotWritten = 0;
        try
        {
            await _loop.WaitAsync(StopLimit, CancellationToken.None);
        }
        catch (TimeoutException)
        {
            NotWritten = Pending;
            _logger.LogCritical("Shutdown timeout: {Pending} changes were not written to the database", NotWritten);
            try
            {
                await _kill.CancelAsync();
            }
            catch (ObjectDisposedException)
            {
                // Dispose already killed the loop (it cancels before it disposes)
            }
        }

        _logger.LogInformation("Write-behind stopped: {Written} changes written while stopping, {NotWritten} not written",
            Committed - before, NotWritten);
    }

    /// <summary>Stops at once without draining (as if the process died); <see cref="StopAsync"/> drains</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _stopping = true;
        _channel.Writer.TryComplete();
        _kill.Cancel();
        _kill.Dispose();
    }

    /// <summary>Ends a <see cref="BeginUnit"/>: its changes are queued together</summary>
    public readonly record struct UnitScope : IDisposable
    {
        private readonly WriteBehindQueue? _queue;

        private readonly bool _drop;

        /// <summary>This scope opened the unit (a nested one is <c>default</c> and joins the outer unit, which commits)</summary>
        public bool IsOwner => _queue is not null;

        internal UnitScope(WriteBehindQueue queue, bool dropUncommitted = false) => (_queue, _drop) = (queue, dropUncommitted);

        /// <summary>
        /// Ends the unit now and completes when all of it is committed; throws <see cref="DeadLetterException"/>
        /// if it was refused (then none of it is written). Inside another unit it only joins that one.
        /// </summary>
        public Task CommitAsync() => _queue?.EndUnitCommittedAsync() ?? Task.CompletedTask;

        public void Dispose()
        {
            if (_drop) _queue?.DropUnit();
            else _queue?.EndUnit();
        }
    }

    private readonly record struct ItemOp(
        bool Delete,
        Guid Id,
        uint PlayerId,
        uint ItemId,
        WindowType Window,
        uint Position,
        byte Count,
        int[] Sockets,
        ItemAttribute[] Attributes,
        MoveTag? Tag = null,
        bool Bound = false);

    /// <summary>All the affects of a player, replacing the saved ones</summary>
    private sealed record AffectsOp(uint PlayerId, AffectData[] Rows, PlayerSession? Session);

    private sealed record SkillOp(Skill Skill, PlayerSession? Session);

    /// <summary>A flag of the server: what to add to it, or (Set) its new value</summary>
    private sealed record FlagOp(string Name, long Value, bool Set);

    /// <summary>The whole state of one quest of a player, replacing the saved one</summary>
    private sealed record QuestOp(uint PlayerId, QuestStateData Data, PlayerSession? Session);

    /// <summary>The row of an item in the storage of an account, or its delete</summary>
    private sealed record StorageItemOp(uint PlayerId, Guid AccountId, Guid Id, bool Delete, uint Position, uint ItemId,
        byte Count, int[] Sockets, ItemAttribute[] Attributes, PlayerSession? Session, MoveTag? Tag);

    /// <summary>What a unit of the storage expects of the rows it moves (<see cref="ExpectStorage"/>)</summary>
    private sealed record StorageExpectOp(uint PlayerId, Guid AccountId, StoredRow[] InStorage, StoredRow[] InBag,
        uint[] FreeCells, StoredRow[] Around, PlayerSession? Session, MarketHold? Hold = null, MarketTake? Take = null,
        SpiritFill? Fill = null, PairChange? Pair = null, LandClaim? Land = null, GuildDonation? Donation = null,
        GuildBuildingClaim? Building = null, GuildMoney? Money = null, GuildBuildingChange? Rebuilt = null, bool NameMark = false);

    /// <summary>The plot a guild takes (<see cref="ClaimGuildLand"/>)</summary>
    private sealed record LandClaim(uint PlotId, uint GuildId, DateTime Now);

    /// <summary>The spirit a member adds to his guild (<see cref="FillGuildSpirit"/>)</summary>
    private sealed record SpiritFill(uint GuildId, int Add);

    /// <summary>A change of a pair (<see cref="ChangePair"/>)</summary>
    private sealed record PairChange(PairChangeKind Kind, uint Low, uint High, DateTime Now, uint By, long Value);

    /// <summary>The fighting points of a pair (<see cref="SavePairPoints"/>); no character wrote it, as a flag of the server</summary>
    private sealed record PairPointsOp(uint RowId, long Units, int Day, long DayUnits);

    /// <summary>A wrong password to count with one atomic update (<see cref="CountWrongStorageTryAsync"/>)</summary>
    private sealed record StorageTryOp(uint PlayerId, Guid AccountId, int MaxTries, DateTime LockedUntil,
        WrongTryResult Verdict, PlayerSession? Session);

    private sealed class WrongTryResult
    {
        public volatile bool Locked; // written by each attempt of the batch: the last one is the one committed
    }

    /// <summary>The whole settings row of the storage of an account, replacing the saved one</summary>
    private sealed record StorageSettingsOp(uint PlayerId, Guid AccountId, StorageSettingsData Data, PlayerSession? Session);

    /// <summary>A guild gets its leader (member row and the id on the player's row)</summary>
    private sealed record GuildFoundingOp(uint GuildId, uint LeaderId, PlayerSession? Session);

    private readonly record struct QuickSlotRow(byte Slot, byte Type, byte Value);

    /// <summary>The whole quick bar of a player, replacing the saved one</summary>
    private sealed record QuickSlotsOp(uint PlayerId, QuickSlotRow[] Rows, PlayerSession? Session);

    /// <summary>All the prices of a player's last shops, replacing the saved ones</summary>
    private sealed record ShopPricesOp(uint PlayerId, ShopPriceData[] Rows, PlayerSession? Session);

    /// <summary>What a batch writes: its ops joined, the last change of each item, player, skill... winning</summary>
    private sealed class Changes
    {
        public readonly Dictionary<Guid, ItemOp> Items = new();
        public readonly List<ItemOp> ItemSeq = new(); // every item change, in order: the movement log needs each step
        public readonly List<(PlayerData Data, MoveTag? Tag)> PlayerSeq = new();
        public readonly Dictionary<uint, PlayerData> Players = new();
        public readonly Dictionary<uint, AffectData[]> Affects = new();
        public readonly Dictionary<(uint, ESkill), Skill> Skills = new();
        public readonly Dictionary<uint, QuickSlotsOp> QuickSlots = new();
        public readonly Dictionary<uint, ShopPricesOp> ShopPrices = new();
        public readonly Dictionary<(uint, string), QuestOp> Quests = new();
        public readonly Dictionary<string, FlagOp> Flags = new();
        public readonly Dictionary<uint, PairPointsOp> PairPoints = new();
        public readonly Dictionary<Guid, StorageItemOp> StorageItems = new();
        public readonly Dictionary<Guid, StorageSettingsOp> StorageSettings = new();
        public readonly List<StorageTryOp> StorageTries = new();
        public readonly List<object> MarketSeq = new(); // inserts, seals and balance adds, in the order they were queued
        public readonly List<GuildFoundingOp> Foundings = new();
        public bool HasExpectations;
        public bool HasSpiritFill;
        public bool HasPair;
        public bool HasLand;
        public readonly HashSet<(uint, long)> Sessions = new(); // who wrote the changes

        public bool IsEmpty => Items.Count == 0 && Players.Count == 0 && Affects.Count == 0 && Skills.Count == 0 &&
                               QuickSlots.Count == 0 && ShopPrices.Count == 0 && Quests.Count == 0 && Flags.Count == 0 && PairPoints.Count == 0 && StorageItems.Count == 0 &&
                               StorageSettings.Count == 0 && StorageTries.Count == 0 && MarketSeq.Count == 0 && Foundings.Count == 0 && !HasSpiritFill && !HasPair && !HasLand; // a refill of the spirit is its own update (a change); a unit that only checks storage or the market has nothing to write and returns early

        public void Deconstruct(out Dictionary<Guid, ItemOp> items, out Dictionary<uint, PlayerData> players,
            out Dictionary<uint, AffectData[]> affects, out Dictionary<(uint, ESkill), Skill> skills,
            out Dictionary<uint, QuickSlotsOp> quickSlots) =>
            (items, players, affects, skills, quickSlots) = (Items, Players, Affects, Skills, QuickSlots);

        public void Clear()
        {
            Items.Clear();
            ItemSeq.Clear();
            PlayerSeq.Clear();
            Players.Clear();
            Affects.Clear();
            Skills.Clear();
            QuickSlots.Clear();
            ShopPrices.Clear();
            Quests.Clear();
            Flags.Clear();
            PairPoints.Clear();
            StorageItems.Clear();
            StorageSettings.Clear();
            StorageTries.Clear();
            MarketSeq.Clear();
            HasExpectations = false;
            HasSpiritFill = false;
            HasPair = false;
            HasLand = false;
            Foundings.Clear();
            Sessions.Clear();
        }

        public void Add(in Op op)
        {
            if (op.Unit is not null)
            {
                foreach (var inner in op.Unit)
                {
                    Add(inner);
                }
            }
            else if (op.Row is AffectsOp affects)
            {
                Sessions.Add(KeyOf(affects.Session, affects.PlayerId));
                Affects[affects.PlayerId] = affects.Rows;
            }
            else if (op.Row is SkillOp { Skill: var skill } skillOp)
            {
                Sessions.Add(KeyOf(skillOp.Session, skill.PlayerId));
                Skills[(skill.PlayerId, skill.SkillId)] = skill;
            }
            else if (op.Row is QuestOp quest)
            {
                Sessions.Add(KeyOf(quest.Session, quest.PlayerId));
                Quests[(quest.PlayerId, quest.Data.QuestId)] = quest;
            }
            else if (op.Row is FlagOp flag)
            {
                // no character wrote it: nothing to check against a session
                Flags[flag.Name] = Flags.TryGetValue(flag.Name, out var before) && !flag.Set
                    ? before with { Value = Math.Clamp(before.Value + flag.Value, -GameFlag.MaxValue, GameFlag.MaxValue) }
                    : flag;
            }
            else if (op.Row is PairPointsOp points)
            {
                PairPoints[points.RowId] = points;
            }
            else if (op.Row is StorageItemOp storage)
            {
                Sessions.Add(KeyOf(storage.Session, storage.PlayerId));
                StorageItems[storage.Id] = storage;
                // the movement log sees the storage as one more owner of the item
                ItemSeq.Add(new ItemOp(storage.Delete, storage.Id, StorageOwner, storage.ItemId, WindowType.INVENTORY,
                    storage.Position, storage.Count, storage.Sockets, storage.Attributes, storage.Tag));
            }
            else if (op.Row is StorageExpectOp expect)
            {
                Sessions.Add(KeyOf(expect.Session, expect.PlayerId));
                HasExpectations = true;
                if (expect.Fill is not null) HasSpiritFill = true;
                if (expect.Pair is not null) HasPair = true;
                if (expect.Land is not null || expect.Building is not null || expect.Rebuilt is not null) HasLand = true;
            }
            else if (op.Row is MarketInsertOp mInsert)
            {
                Sessions.Add(KeyOf(mInsert.Session, mInsert.PlayerId));
                MarketSeq.Add(mInsert);
                var r = mInsert.Row;
                ItemSeq.Add(new ItemOp(false, r.ItemId, MarketOwner, r.Vnum, WindowType.INVENTORY, 0, r.Count,
                    [r.Socket0, r.Socket1, r.Socket2], [], mInsert.Tag));
            }
            else if (op.Row is MarketSealOp mSeal)
            {
                Sessions.Add(KeyOf(mSeal.Session, mSeal.PlayerId));
                MarketSeq.Add(mSeal);
                // a box row is still in the market, so only a deleted one leaves the log's owner
                if (mSeal.Seal == MarketSeal.Delete)
                {
                    ItemSeq.Add(new ItemOp(true, mSeal.ItemId, MarketOwner, mSeal.Vnum, WindowType.INVENTORY, 0, mSeal.Count, [], [],
                        mSeal.Tag));
                }
            }
            else if (op.Row is MarketSaleOp mSale)
            {
                Sessions.Add(KeyOf(mSale.Session, mSale.PlayerId));
                MarketSeq.Add(mSale);
            }
            else if (op.Row is MarketBalanceOp mBalance)
            {
                Sessions.Add(KeyOf(mBalance.Session, mBalance.PlayerId));
                MarketSeq.Add(mBalance);
            }
            else if (op.Row is StorageTryOp attempt)
            {
                Sessions.Add(KeyOf(attempt.Session, attempt.PlayerId));
                StorageTries.Add(attempt);
            }
            else if (op.Row is StorageSettingsOp settings)
            {
                Sessions.Add(KeyOf(settings.Session, settings.PlayerId));
                StorageSettings[settings.AccountId] = settings;
            }
            else if (op.Row is GuildFoundingOp founding)
            {
                Sessions.Add(KeyOf(founding.Session, founding.LeaderId));
                Foundings.Add(founding);
            }
            else if (op.Row is QuickSlotsOp quickSlots)
            {
                Sessions.Add(KeyOf(quickSlots.Session, quickSlots.PlayerId));
                QuickSlots[quickSlots.PlayerId] = quickSlots;
            }
            else if (op.Row is ShopPricesOp prices)
            {
                Sessions.Add(KeyOf(prices.Session, prices.PlayerId));
                ShopPrices[prices.PlayerId] = prices;
            }
            else if (op.Player is not null)
            {
                Sessions.Add(KeyOf(op.Row as PlayerSession, op.Player.Id));
                Players[op.Player.Id] = op.Player;
                PlayerSeq.Add((op.Player, op.Tag));
            }
            else
            {
                Sessions.Add(KeyOf(op.Row as PlayerSession, op.Item.PlayerId));
                Items[op.Item.Id] = op.Item;
                ItemSeq.Add(op.Item);
            }
        }
    }

    /// <summary>
    /// One change, a flush marker, or a unit of changes; <c>Done</c> completes when it is committed. <c>Row</c> is
    /// an <see cref="AffectsOp"/>, a <see cref="SkillOp"/>, a <see cref="QuestOp"/>, a <see cref="QuickSlotsOp"/> or a <see cref="ShopPricesOp"/>, and for an item or a player
    /// the <see cref="PlayerSession"/> that wrote it (null: session 0): one field for them keeps the op, which every
    /// change of the tick copies into the queue, as small as it was
    /// </summary>
    private readonly record struct Op(
        ItemOp Item,
        PlayerData? Player,
        TaskCompletionSource? Flush,
        Op[]? Unit,
        TaskCompletionSource? Done,
        object? Row = null,
        MoveTag? Tag = null);
}
