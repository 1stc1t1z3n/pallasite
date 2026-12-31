using AwesomeAssertions;
using Core.Persistence;
using CsCheck;
using Game.Tests.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pallasite;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Extensions;
using Pallasite.Tests;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>
/// QM-03: the quest states through the write-behind queue (ADR-003) on a real database; every theory runs on SQLite,
/// MySQL and PostgreSQL (the last two need Docker: they are skipped without it, and run in the CI)
/// </summary>
public class QuestStatePersistenceTests(TestDatabases databases, ITestOutputHelper output) : IAsyncLifetime
{
    private const uint VNUM = 27001;
    private readonly WriteFailures _writeFailures = new();
    private readonly RowsRead _rowsRead = new();
    private ServiceProvider _services = null!;
    private WriteBehindQueue _queue = null!;
    private AsyncServiceScope _scope;
    private GameDbContext _db = null!;
    private IQuestStateRepository _repository = null!;
    private uint[] _players = [];

    public async ValueTask InitializeAsync()
    {
        var provider = TestDatabases.CurrentProvider;
        var connectionString = await databases.CreateAsync(provider);
        _services = new ServiceCollection()
            .AddPallasiteTestLogger()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddGameDatabase()
            .Configure<DatabaseOptions>(HostingOptions.MODE_GAME, opts =>
            {
                opts.ConnectionString = connectionString;
                opts.Provider = provider;
            })
            .AddSingleton<IInterceptor>(_writeFailures)
            .AddSingleton<IInterceptor>(_rowsRead)
            .BuildServiceProvider();
        _queue = _services.GetRequiredService<WriteBehindQueue>();
        _scope = _services.CreateAsyncScope();
        _db = _scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await _db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        _repository = _scope.ServiceProvider.GetRequiredService<IQuestStateRepository>();
        var players = _scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>();
        for (var i = 0; i < 3; i++)
        {
            await players.CreateAsync(new PlayerData { AccountId = Guid.NewGuid(), Name = $"Player{i}" });
        }

        _players = await _db.Players.Select(x => x.Id).ToArrayAsync(TestContext.Current.CancellationToken);
        _queue.RetryBaseDelay = TimeSpan.FromMilliseconds(1);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is null) return; // skipped before the database was built (no Docker)
        _queue.Dispose();
        await _db.DisposeAsync();
        await _scope.DisposeAsync();
        await _services.DisposeAsync();
    }

    private static QuestStateData Data(string id, string state, params (string, int)[] flags) =>
        new(id, state, [.. flags.Select(x => new KeyValuePair<string, int>(x.Item1, x.Item2))]);

    private async Task<QuestStateData[]> SavedAsync(uint player)
    {
        await _queue.FlushAsync();
        return [.. (await _repository.GetAsync(player)).OrderBy(x => x.QuestId, StringComparer.Ordinal)
            .Select(x => x with { Flags = [.. x.Flags.OrderBy(f => f.Key, StringComparer.Ordinal)] })];
    }

    private sealed class RowsRead : DbCommandInterceptor
    {
        private int _rows;

        public int Rows { get => Volatile.Read(ref _rows); set => Volatile.Write(ref _rows, value); }

        public override InterceptionResult DataReaderDisposing(System.Data.Common.DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
        {
            Interlocked.Add(ref _rows, eventData.ReadCount);
            return result;
        }
    }

    /// <summary>A counted kill saves one quest: what the player's other quests hold is not read for it, however much a long life has left there</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Save_OfOneQuest_ReadsOnlyItsOwnRowsAsync(DatabaseProvider provider)
    {
        var most = 0;
        foreach (var (player, names) in new[] { (_players[0], 256), (_players[1], QuestState.MaxFlagsPerPlayer) })
        {
            var quests = names / 4; // four names each
            for (var q = 0; q < quests; q++) _queue.SaveQuestState(player, Data($"q{q}", "done", ("a", 1), ("b", 2), ("c", 3), ("d", 4)), null);
            await _queue.FlushAsync();
            for (var i = 0; i < 20; i++) await OneAsync(100 + i); // the first ones compile the queries

            _rowsRead.Rows = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 50; i++) await OneAsync(i + 1);
            var save = clock.Elapsed.TotalMilliseconds / 50;
            var rows = _rowsRead.Rows / 50;

            clock.Restart();
            for (var i = 0; i < 50; i++) (await _repository.GetAsync(player)).Should().HaveCount(quests);
            output.WriteLine($"{names} names: a save reads {rows} rows and takes {save:F2} ms; the load at entry takes {clock.Elapsed.TotalMilliseconds / 50:F2} ms");
            most = Math.Max(most, rows);

            async Task OneAsync(int a)
            {
                _queue.SaveQuestState(player, Data("q0", "done", ("a", a), ("b", 2), ("c", 3), ("d", 4)), null);
                await _queue.FlushAsync();
            }
        }

        most.Should().BeLessThanOrEqualTo(10, "the quest has one row and four names");
    }

    /// <summary>Two quests of one player saved one after the other, a name that goes, and a quest that begins again with the mark of what it paid: each write is of its own quest</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Save_OneAfterTheOther_EndsAsTheLastOfEachAsync(DatabaseProvider provider)
    {
        _queue.SaveQuestState(_players[0], Data("a", "hunt", ("kills", 1), ("way", 2), ("paid_x", 1)), null);
        _queue.SaveQuestState(_players[0], Data("b", "hunt", ("kills", 7)), null);
        _queue.SaveQuestState(_players[1], Data("a", "hunt", ("kills", 5)), null);
        await _queue.FlushAsync();
        _queue.SaveQuestState(_players[0], Data("a", "hunt", ("kills", 2), ("paid_x", 1)), null); // a name goes
        await _queue.FlushAsync();
        _queue.SaveQuestState(_players[0], Data("b", "back", ("kills", 8)), null);
        _queue.SaveQuestState(_players[0], Data("a", "first", ("paid_x", 1)), null); // begun again
        await _queue.FlushAsync();
        _queue.SaveQuestState(_players[0], Data("a", "first", ("kills", 1), ("paid_x", 1)), null);

        (await SavedAsync(_players[0])).Should().BeEquivalentTo([Data("a", "first", ("kills", 1), ("paid_x", 1)), Data("b", "back", ("kills", 8))], o => o.WithStrictOrdering());
        (await SavedAsync(_players[1])).Should().BeEquivalentTo([Data("a", "hunt", ("kills", 5))]);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Save_StateAndFlags_ComeBackEqualAsync(DatabaseProvider provider)
    {
        _queue.SaveQuestState(_players[0], Data("sino_01", "step5", ("kills", 5), ("neg", -3), ("big", int.MaxValue)), null);
        _queue.SaveQuestState(_players[0], Data("sino_02", "", ("a", 1)), null);
        _queue.SaveQuestState(_players[1], Data("sino_01", "step1"), null);

        (await SavedAsync(_players[0])).Should().BeEquivalentTo([
            Data("sino_01", "step5", ("big", int.MaxValue), ("kills", 5), ("neg", -3)),
            Data("sino_02", "", ("a", 1)),
        ], o => o.WithStrictOrdering());
        (await SavedAsync(_players[1])).Should().BeEquivalentTo([Data("sino_01", "step1")]);
        (await SavedAsync(_players[2])).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Save_ReplacesTheWholeState_RemovedFlagsAndEmptyStatesLeaveNoRowAsync(DatabaseProvider provider)
    {
        _queue.SaveQuestState(_players[0], Data("q", "a", ("x", 1), ("y", 2), ("z", 3)), null);
        _queue.SaveQuestState(_players[0], Data("q", "b", ("y", 9), ("w", 4)), null);
        (await SavedAsync(_players[0])).Should().BeEquivalentTo([Data("q", "b", ("w", 4), ("y", 9))]);

        _queue.SaveQuestState(_players[0], Data("q", ""), null);

        (await SavedAsync(_players[0])).Should().BeEmpty();
        (await _db.PlayerQuests.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        (await _db.PlayerQuestFlags.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Save_OfOneQuest_LeavesTheRowsOfTheOthersAndOfRemovedQuestsAsync(DatabaseProvider provider)
    {
        _queue.SaveQuestState(_players[0], Data("kept", "k", ("a", 1)), null);
        _queue.SaveQuestState(_players[0], Data("removed_quest", "r", ("b", 2)), null);
        await _queue.FlushAsync();

        _queue.SaveQuestState(_players[0], Data("kept", "k2", ("a", 5)), null);
        _queue.SaveQuestState(_players[0], Data("kept", ""), null);
        _queue.SaveQuestState(_players[0], Data("other", "o"), null);

        (await SavedAsync(_players[0])).Should().BeEquivalentTo([
            Data("other", "o"),
            Data("removed_quest", "r", ("b", 2)),
        ], o => o.WithStrictOrdering());
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Save_OfARenamedQuest_MovesTheRowsOfTheOlderIdsAsync(DatabaseProvider provider)
    {
        _queue.SaveQuestState(_players[0], Data("old_name", "mid", ("n", 2)), null);
        _queue.SaveQuestState(_players[1], Data("old_name", "mid"), null);
        await _queue.FlushAsync();

        _queue.SaveQuestState(_players[0], Data("new_name", "mid", ("n", 2)) with { Replaces = ["old_name", "older"] }, null);

        (await SavedAsync(_players[0])).Should().BeEquivalentTo([Data("new_name", "mid", ("n", 2))]);
        (await SavedAsync(_players[1])).Should().BeEquivalentTo([Data("old_name", "mid")], "another player is untouched");
    }

    /// <summary>One batch with a write of the old id and one of the quest that took its place: the new one is what is left, whichever came first</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Save_OfAnIdThatTheSameBatchReplaces_IsSkippedInEitherOrderAsync(DatabaseProvider provider)
    {
        var old = Data("old_name", "late", ("n", 9), ("paid_x", 1));
        var renamed = Data("new_name", "mid", ("n", 2), ("paid_x", 1)) with { Replaces = ["old_name"] };
        foreach (var (player, saved) in new[] { (_players[0], true), (_players[1], true), (_players[2], false) })
        {
            if (saved) _queue.SaveQuestState(player, Data("old_name", "mid", ("n", 1), ("paid_x", 1)), null);
        }

        await _queue.FlushAsync();
        foreach (var (player, both) in new[] { (_players[0], new[] { old, renamed }), (_players[1], [renamed, old]), (_players[2], [renamed, old]) })
        {
            using (_queue.BeginUnit()) // one batch for certain
            {
                foreach (var one in both) _queue.SaveQuestState(player, one, null);
            }

            (await SavedAsync(player)).Should().BeEquivalentTo([Data("new_name", "mid", ("n", 2), ("paid_x", 1))]);
        }
    }

    /// <summary>The step, the item and the yang of a reward are one unit: the database refuses the item, none is written</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Unit_QuestItemAndGold_WhenTheDatabaseRefusesOne_WritesNoneAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var player = await _db.Players.AsNoTracking().SelectPlayerData().FirstAsync(x => x.Id == _players[0], ct);
        var goldBefore = player.Gold;
        _queue.SaveQuestState(_players[0], Data("q", "before"), null);
        await _queue.FlushAsync();
        var insertItem = WriteFailures.Matches("INSERT", "Items");
        _writeFailures.When(command => insertItem(command));

        using (_queue.BeginUnit())
        {
            _queue.SaveQuestState(_players[0], Data("q", "after", ("done", 1)), null);
            _queue.SaveItem(new ItemInstance { ItemId = VNUM, PlayerId = _players[0], Count = 1 }, null);
            player.Gold = goldBefore + 1_000;
            _queue.SavePlayer(player, null);
        }

        await _queue.FlushAsync();
        _queue.DeadLettered.Should().Be(1);
        (await _repository.GetAsync(_players[0])).Should().BeEquivalentTo([Data("q", "before")]);
        (await _db.Players.AsNoTracking().Where(x => x.Id == _players[0]).Select(x => x.Gold).SingleAsync(ct))
            .Should().Be(goldBefore);
        (await _db.Items.CountAsync(ct)).Should().Be(0);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Unit_QuestItemAndGold_WhenNothingFails_WritesAllAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var player = await _db.Players.AsNoTracking().SelectPlayerData().FirstAsync(x => x.Id == _players[0], ct);
        var goldBefore = player.Gold;

        using (var unit = _queue.BeginUnit())
        {
            _queue.SaveQuestState(_players[0], Data("q", "after", ("done", 1)), null);
            _queue.SaveItem(new ItemInstance { ItemId = VNUM, PlayerId = _players[0], Count = 1 }, null);
            player.Gold = goldBefore + 1_000;
            _queue.SavePlayer(player, null);
            await unit.CommitAsync();
        }

        (await _repository.GetAsync(_players[0])).Should().BeEquivalentTo([Data("q", "after", ("done", 1))]);
        (await _db.Players.AsNoTracking().Where(x => x.Id == _players[0]).Select(x => x.Gold).SingleAsync(ct))
            .Should().Be(goldBefore + 1_000);
        (await _db.Items.CountAsync(x => x.PlayerId == _players[0], ct)).Should().Be(1);
    }

    /// <summary>A quest write the database refuses while it answers: dead letter, the player is reported, nothing of it is kept</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Save_DatabaseRefuses_IsADeadLetter_AndTheLaterSavesOfThatSessionAreDroppedAsync(DatabaseProvider provider)
    {
        var reported = new List<uint>();
        _queue.PlayerDeadLettered += (id, _) => reported.Add(id);
        _queue.SaveQuestState(_players[0], Data("q", "one"), null);
        await _queue.FlushAsync();
        var insertQuest = WriteFailures.Matches("INSERT", "PlayerQuestFlags");
        _writeFailures.When(command => insertQuest(command));

        _queue.SaveQuestState(_players[0], Data("q", "two", ("a", 1)), null);
        _queue.SaveQuestState(_players[1], Data("q", "other"), null); // another player: fine
        await _queue.FlushAsync();
        _writeFailures.Stop();
        _queue.SaveQuestState(_players[0], Data("q", "three"), null); // the same session, after the dead letter: dropped
        await _queue.FlushAsync();

        reported.Should().Equal(_players[0]);
        (await SavedAsync(_players[0])).Should().BeEquivalentTo([Data("q", "one")]);
        (await SavedAsync(_players[1])).Should().BeEquivalentTo([Data("q", "other")]);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task DeletedCharacter_TakesItsQuestStateAlong_AndALateWriteIsRefusedAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        _queue.SaveQuestState(_players[0], Data("q", "s", ("a", 1)), null);
        _queue.SaveQuestState(_players[1], Data("q", "s", ("a", 1)), null);
        await _queue.FlushAsync();
        var superseded = new List<uint>();
        _queue.SessionSuperseded += (id, _) => superseded.Add(id);

        await _scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>()
            .DeletePlayerAsync(new PlayerData { Id = _players[0] });

        (await _db.PlayerQuests.CountAsync(x => x.PlayerId == _players[0], ct)).Should().Be(0);
        (await _db.PlayerQuestFlags.CountAsync(x => x.PlayerId == _players[0], ct)).Should().Be(0);
        (await _db.PlayerQuests.CountAsync(x => x.PlayerId == _players[1], ct)).Should().Be(1);
        _queue.SaveQuestState(_players[0], Data("q", "late", ("a", 2)), null); // a session that still holds the deleted one
        await _queue.FlushAsync();
        superseded.Should().Equal(_players[0]);
        (await _db.PlayerQuests.CountAsync(ct)).Should().Be(1);
    }

    // ---- property: memory equals the database after random operations ----

    private abstract record Op;

    private sealed record SetName(int Player, int Quest, int Name) : Op;

    private sealed record SetFlag(int Player, int Quest, int Flag, int Value) : Op;

    private sealed record AddFlag(int Player, int Quest, int Flag, int Delta) : Op;

    private sealed record Clear(int Player, int Quest, int Flag) : Op;

    private sealed record Reset(int Player, int Quest) : Op;

    private sealed record Transition(int Player, int Quest, int From, int To) : Op;

    private sealed record Flush : Op;

    private sealed record Unit(Op[] Ops) : Op;

    private static readonly Gen<Op> SingleOp = Gen.Frequency<Op>(
        (3, Gen.Select(Gen.Int[0, 1], Gen.Int[0, 2], Gen.Int[0, 3], (p, q, n) => (Op)new SetName(p, q, n))),
        (6, Gen.Select(Gen.Int[0, 1], Gen.Int[0, 2], Gen.Int[0, 5], Gen.Int[-3, 3],
            (p, q, f, v) => (Op)new SetFlag(p, q, f, v))),
        (4, Gen.Select(Gen.Int[0, 1], Gen.Int[0, 2], Gen.Int[0, 5], Gen.Int[-2, 4],
            (p, q, f, d) => (Op)new AddFlag(p, q, f, d))),
        (2, Gen.Select(Gen.Int[0, 1], Gen.Int[0, 2], Gen.Int[0, 5], (p, q, f) => (Op)new Clear(p, q, f))),
        (1, Gen.Select(Gen.Int[0, 1], Gen.Int[0, 2], (p, q) => (Op)new Reset(p, q))),
        (3, Gen.Select(Gen.Int[0, 1], Gen.Int[0, 2], Gen.Int[0, 3], Gen.Int[0, 3],
            (p, q, a, b) => (Op)new Transition(p, q, a, b))));

    private static readonly Gen<Op> AnyOp = Gen.Frequency<Op>(
        (14, SingleOp),
        (2, Gen.Const<Op>(new Flush())),
        (2, SingleOp.Array[1, 4].Select(x => (Op)new Unit(x))));

    private static readonly string[] Names = ["", "s1", "s2", "s3"];

    /// <summary>
    /// 2 players with 3 quests each, random changes (single, in units, with a flush now and then): after every flush
    /// and at the end the database holds exactly what the memory has, and nothing a quest set to 0 or to empty
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task RandomOperations_MemoryEqualsTheDatabaseAsync(DatabaseProvider provider)
    {
        await AnyOp.Array[1, 40].SampleAsync(async ops =>
        {
            await _db.PlayerQuestFlags.ExecuteDeleteAsync();
            await _db.PlayerQuests.ExecuteDeleteAsync();
            var budgets = new[] { new QuestFlagBudget(), new QuestFlagBudget() };
            var states = Enumerable.Range(0, 2).Select(p => Enumerable.Range(0, 3).Select(q =>
            {
                var state = new QuestState($"q{q}", budgets[p]);
                var player = _players[p];
                state.Changed += s => _queue.SaveQuestState(player, s.ToData(), null);
                return state;
            }).ToArray()).ToArray();

            foreach (var op in ops) await ApplyAsync(op, states);

            await AssertSameAsync(states);
        }, iter: provider == DatabaseProvider.SQLITE ? 150 : 15, threads: 1, writeLine: TestContext.Current.TestOutputHelper!.WriteLine);
    }

    private async Task ApplyAsync(Op op, QuestState[][] states)
    {
        switch (op)
        {
            case Flush:
                await AssertSameAsync(states);
                break;
            case Unit unit:
                using (_queue.BeginUnit())
                {
                    foreach (var inner in unit.Ops) await ApplyAsync(inner, states);
                }

                break;
            case SetName x:
                states[x.Player][x.Quest].SetName(Names[x.Name]);
                break;
            case SetFlag x:
                states[x.Player][x.Quest].TrySetFlag($"f{x.Flag}", x.Value);
                break;
            case AddFlag x:
                // adds 0 or more flags: a limit may stop it, which is not a failure of the property
                var state = states[x.Player][x.Quest];
                var value = state.GetFlag($"f{x.Flag}") + x.Delta;
                state.TrySetFlag($"f{x.Flag}", value);
                break;
            case Clear x:
                states[x.Player][x.Quest].ClearFlag($"f{x.Flag}");
                break;
            case Reset x:
                states[x.Player][x.Quest].Reset();
                break;
            case Transition x:
                states[x.Player][x.Quest].TryTransition(Names[x.From], Names[x.To]);
                break;
        }
    }

    private async Task AssertSameAsync(QuestState[][] states)
    {
        for (var p = 0; p < states.Length; p++)
        {
            var expected = states[p].Where(x => !x.IsEmpty)
                .Select(x => x.ToData()).Select(x => x with { Flags = [.. x.Flags.OrderBy(f => f.Key, StringComparer.Ordinal)] })
                .OrderBy(x => x.QuestId, StringComparer.Ordinal).ToArray();
            (await SavedAsync(_players[p])).Should().BeEquivalentTo(expected, o => o.WithStrictOrdering(),
                $"player {p} after the changes were flushed");
        }
    }

    [Fact]
    public async Task Poison_IsRefusedBeforeTheQueue_ForAFlagNameThatDoesNotFitTheColumnAsync()
    {
        // the state class is what keeps names inside the 32 characters of the column: a name over it never gets here
        var state = new QuestState("q");

        state.Invoking(x => x.SetFlag(new string('a', 33), 1)).Should().Throw<ArgumentException>();
        await _queue.FlushAsync();
        _queue.DeadLettered.Should().Be(0);
    }
}
