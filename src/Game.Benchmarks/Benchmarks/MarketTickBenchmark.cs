using NSubstitute;
using BenchmarkDotNet.Attributes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets.Market;
using Pallasite.Game;
using Pallasite.Game.Market;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// One tick at the server's 100 Hz with 240 players, the market off or on with 20,000 listings, and the requests that its limits allow for 240
/// accounts (see Step). The modes split the cost: Idle is the market that is on and asked nothing (the copy, the jobs); Search adds the searches;
/// Full adds the quotes, the opens and the purchases. The requests go through <see cref="MarketHandlers"/> on the tick, as the server runs them, and what
/// they answer is counted after the setup so that a run in which every request is refused cannot pass for a fast one. The 5 % rule of the project is
/// judged between Off and Full.
/// ponytail: the sales (a listing) are not made here: they need a character row and a bag, which the benchmark world has not; the E2E of the market covers them.
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class MarketTickBenchmark : IDisposable
{
    /// <summary>Off: no market. Idle: on, 20,000 listings, no request (the copy and the end job). Search: and the searches. Full: and the quotes, the opens and the purchases.</summary>
    [Params(Load.Off, Load.Idle, Load.Search, Load.Full)] public Load Mode;

    public enum Load { Off, Idle, Search, Full }

    private bool MarketOn => Mode != Load.Off;

    [Params(20_000)] public int Listings;

    private const int Players = 240;
    private TickWorld _world = null!;
    private SimulationThread _simulation = null!;
    private MarketHandlers _handlers = null!;
    private uint _tick;
    private uint _request;
    private uint[] _numbers = [];
    private long[] _prices = [];

    /// <summary>The same item for every vnum: the market only needs its type and size</summary>
    private sealed class Items : IItemManager
    {
        private static readonly ItemData Data = new() { Id = 27042, Size = 1, TranslatedName = "Item" };
        public ItemData? GetItem(uint id) => Data;
        public bool TryGetItem(uint id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ItemData? itemData) { itemData = Data; return true; }
        public ItemData? GetItemByName(ReadOnlySpan<char> name) => Data;
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;
        public ItemInstance CreateItem(ItemData proto, byte count = 1) => new() { ItemId = proto.Id, Count = count };
    }

    [GlobalSetup]
    public void GlobalSetup()
    {
        var settings = new Dictionary<string, string?>
        {
            { "Game:Market:Enabled", MarketOn ? "true" : "false" }, { "Game:Market:MinLevel", "1" }, { "Game:Market:HiddenSeconds", "0" },
        };
        if (Environment.GetEnvironmentVariable("PALLASITE_BENCH_MYSQL") is { Length: > 0 } mysql)
        {
            settings["Database:Provider"] = "mysql"; // a database that waits really: a container on 127.0.0.1, started by the one who runs this
            settings["Database:ConnectionString"] = mysql;
        }

        _world = new TickWorld(0, Players, items: new Items(), settings: settings, firstPlayerId: 1, configure: services =>
        {
            // the sanctions are the auth server's, which is not here: nobody is banned
            var sanctions = NSubstitute.Substitute.For<ISanctionService>();
            sanctions.BlockedAmongAsync(NSubstitute.Arg.Any<IReadOnlyCollection<Guid>>(), NSubstitute.Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<Guid>>([]));
            services.AddSingleton(sanctions);
            // the proof of where a call of the market's database starts and how long it runs before its first wait
            var shipped = services.Last(d => d.ServiceType == typeof(IMarketRepository)).ImplementationFactory!;
            services.AddScoped<IMarketRepository>(sp => Timed<IMarketRepository>.Wrap((IMarketRepository)shipped(sp), () => _simulation?.IsCurrent ?? false));
        });
        _simulation = _world.Get<SimulationThread>();
        _simulation.Enter(); // this thread is the tick, as the server's loop is
        for (var i = 0; i < _world.Connections.Count; i++) _world.Connections[i].AccountId = Guid.NewGuid();
        for (var i = 0; i < _world.Players.Count; i++)
        {
            var data = _world.Players[i].Player;
            data.Gold = 50_000_000;
            data.AccountId = _world.Connections[i].AccountId!.Value;
        }

        if (MarketOn)
        {
            using var scope = _world.Get<IServiceScopeFactory>().CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var now = Environment.GetEnvironmentVariable("PALLASITE_BENCH_MYSQL") is { Length: > 0 } ? DateTime.UtcNow : _world.Get<TimeProvider>().GetUtcNow().UtcDateTime; // MySQL judges by its own clock // the clock of the world is a fake one: listings in real time would be in its future
            var known = db.Players.Select(x => x.Id).ToHashSet(); // the world may have written some already
            foreach (var d in _world.Players.Select(x => x.Player))
            {
                if (known.Contains(d.Id)) continue;
                db.Players.Add(new Player
                {
                    Id = d.Id, AccountId = d.AccountId, Name = d.Name, Empire = EEmpire.CHUNJO, CreatedAt = now, UpdatedAt = now, PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = 30, Experience = 0,
                    Gold = d.Gold, St = 0, Ht = 0, Dx = 0, Iq = 0, PositionX = 0, PositionY = 0, Health = 1, Mana = 1, Stamina = 0, BodyPart = 0, HairPart = 0,
                    GivenStatusPoints = 0, AvailableStatusPoints = 0, AvailableSkillPoints = 0,
                });
            }

            var seller = Guid.NewGuid();
            for (var i = 0; i < Listings; i++)
            {
                db.MarketListings.Add(new MarketListing
                {
                    ItemId = Guid.NewGuid(), Vnum = 27042u + (uint)(i % 50), Count = 1, Price = 10_000 + (i * 37 % 90_000), SellerAccountId = seller,
                    SellerPlayerId = 1, SellerName = "Seller", VisibleAt = now.AddDays(-1), EndsAt = now.AddDays(7), CreatedAt = now.AddDays(-1),
                });
            }

            db.SaveChanges();
            var rows = db.MarketListings.Select(x => new { x.Number, x.Price }).ToList();
            _numbers = [.. rows.Select(x => x.Number)];
            _prices = [.. rows.Select(x => x.Price)];
        }

        _handlers = new MarketHandlers(_world.Get<MarketService>(), _world.Get<TimeProvider>());
        foreach (var c in _world.Connections) c.Packets = [];
        for (var i = 0; i < 400; i++) Step(); // the first copy, the caches, the pool
        Drain();
        foreach (var c in _world.Connections) c.Packets = [];

        // Paced: ten seconds at the server's own 100 Hz, so the requests arrive at the rate that the limits allow and the pool has the time that it
        // has in production; each step is timed alone. This is what the tick pays (BenchmarkDotNet below runs the steps back to back, which is
        // a hundred times the request rate, and only compares the modes).
        Paced(new double[500]); // warm: the first purchases, the plans of the first queries, the compiler
        var gc = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration());
        var times = new double[1000];
        Paced(times);
        Drain();
        var slow = Enumerable.Range(0, times.Length).OrderByDescending(i => times[i]).Take(5).Select(i => $"{i}:{times[i]:F0}");
        var pause = GC.GetTotalPauseDuration() - gc.Item4;
        Console.WriteLine($"// market {Mode}: slowest steps {string.Join(' ', slow)}; GC in the run gen0 {GC.CollectionCount(0) - gc.Item1}, gen1 {GC.CollectionCount(1) - gc.Item2}, gen2 {GC.CollectionCount(2) - gc.Item3}, paused {pause.TotalMilliseconds:F1} ms");
        Array.Sort(times);
        var replies = _world.Connections.SelectMany(c => c.Packets!).OfType<MarketReply>().GroupBy(r => (MarketCode)r.Code).Select(g => $"{g.Key} {g.Count()}");
        var pages = _world.Connections.SelectMany(c => c.Packets!).OfType<MarketPage>().Count();
        Console.WriteLine($"// market {Mode}: paced tick mean {times.Average():F0} us, p50 {times[500]:F0}, p99 {times[990]:F0}, max {times[^1]:F0} (budget 10000); " +
                          $"{_world.LoggedErrors} errors logged; pages {pages}; replies: {string.Join(", ", replies)}");
        Timed<IMarketRepository>.Print($"market {Mode}");
        foreach (var c in _world.Connections) c.Packets = null; // a list that grows would be measured
    }

    /// <summary>Steps at the server's own 100 Hz, each one timed alone (microseconds)</summary>
    private void Paced(double[] times)
    {
        var next = System.Diagnostics.Stopwatch.GetTimestamp();
        var step = System.Diagnostics.Stopwatch.Frequency / 100;
        for (var i = 0; i < times.Length; i++)
        {
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Step();
            times[i] = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
            next += step;
            while (System.Diagnostics.Stopwatch.GetTimestamp() < next) Thread.Sleep(0);
        }
    }

    /// <summary>Ticks for two seconds without new requests' worth of waiting: the answers that are still on their way come back to the tick</summary>
    private void Drain()
    {
        var limit = Environment.TickCount64 + 2_000;
        while (Environment.TickCount64 < limit)
        {
            Thread.Sleep(10);
            _world.Tick(10);
        }
    }

    private void Step()
    {
        // the rates the limits of the market allow for 240 accounts: a search by an account each 3.75 s is 64 a second (0.64 a tick, under 20 a
        // minute for each); a purchase each 20 s is 12 a second (one each 8 ticks); a quote and an open come with one search in 4
        if (Mode >= Load.Search && Allows("search") && (Evening ? _tick % 20 == 0 : _tick % 25 < 16)) Send(new MarketSearch { Request = ++_request, ItemName = "Item" }, (int)(_searches++ % Players));
        if (Mode == Load.Full)
        {
            if (Evening ? _tick % 50 == 0 : _tick % 4 == 0)
            {
                var q = _quotes++;
                if (Allows("quote")) Send(new MarketQuote { Request = ++_request, Number = _numbers[(int)(q % (uint)_numbers.Length)] }, (int)((q + 1) % Players));
                if (!Evening && Allows("open")) Send(new MarketOpen { Request = ++_request }, (int)((q + 121) % Players)); // another account: two looks of one are under the look pace
            }

            if ((Evening ? _tick % 100 == 0 : _tick % 8 == 0) && Allows("buy"))
                Send(new MarketAct { Request = ++_request, Kind = (byte)MarketActKind.Buy, Number = _numbers[(int)(_buys % (uint)_numbers.Length)], Price = (uint)_prices[(int)(_buys++ % (uint)_numbers.Length)] }, (int)(_buys % Players));
        }

        _tick++;
        _world.Tick(10);
    }

    private uint _searches, _quotes, _buys;

    /// <summary>For gcprobe: the world, to read the copy's queries</summary>
    internal TickWorld World => _world;

    // PALLASITE_BENCH_ONLY=search|quote|open|buy keeps one kind of request (the same rate as in Full); PALLASITE_BENCH_EVENING=1 is a full evening of a
    // realm instead: 5 searches, 2 quotes and 1 purchase a second at 100 ticks a second
    private static readonly string? Only = Environment.GetEnvironmentVariable("PALLASITE_BENCH_ONLY");
    private static readonly bool Evening = Environment.GetEnvironmentVariable("PALLASITE_BENCH_EVENING") == "1";
    private static bool Allows(string kind) => Only is not { Length: > 0 } || Only == kind;

    private void Send<T>(T packet, int player) where T : Pallasite.Networking.IPacketSerializable
    {
        var connection = _world.Connections[player];
        _ = _simulation.RunAsync(() => HandleAsync(packet, connection));
    }

    private Task HandleAsync<T>(T packet, FakeConnection connection) => packet switch
    {
        MarketSearch s => _handlers.ExecuteAsync(new GamePacketContext<MarketSearch>(s, connection)),
        MarketQuote q => _handlers.ExecuteAsync(new GamePacketContext<MarketQuote>(q, connection)),
        MarketOpen o => _handlers.ExecuteAsync(new GamePacketContext<MarketOpen>(o, connection)),
        MarketAct a => _handlers.ExecuteAsync(new GamePacketContext<MarketAct>(a, connection)),
        _ => Task.CompletedTask,
    };

    [Benchmark]
    [ProbePeriod(200)] // the searches repeat each 25 ticks, the quotes each 4 and the purchases each 8
    public void MarketTick() => Step();

    public void Dispose() => _world.Dispose();
}

/// <summary>Counts, for each call of an interface, how many started on the tick and how long they ran before they returned their task (the part before the first wait)</summary>
public class Timed<T> : System.Reflection.DispatchProxy where T : class
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Calls, long OnTick, long Ticks, long Max)> Stats = new();
    private T _target = null!;
    private Func<bool> _onTick = null!;

    public static T Wrap(T target, Func<bool> onTick)
    {
        var proxy = Create<T, Timed<T>>();
        var timed = (Timed<T>)(object)proxy;
        (timed._target, timed._onTick) = (target, onTick);
        return proxy;
    }

    protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(method);
        var onTick = _onTick();
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            return method!.Invoke(_target, args);
        }
        finally
        {
            var spent = System.Diagnostics.Stopwatch.GetTimestamp() - start;
            Stats.AddOrUpdate(method!.Name, _ => (1, onTick ? 1 : 0, spent, spent),
                (_, s) => (s.Calls + 1, s.OnTick + (onTick ? 1 : 0), s.Ticks + spent, Math.Max(s.Max, spent)));
        }
    }

    public static void Print(string what)
    {
        foreach (var (name, s) in Stats.OrderByDescending(x => x.Value.Ticks))
        {
            Console.WriteLine($"// {what}: {name,-22} calls {s.Calls,5}, on the tick {s.OnTick,5}, sync part mean {s.Ticks * 1e6 / System.Diagnostics.Stopwatch.Frequency / s.Calls,8:F0} us, max {s.Max * 1e6 / System.Diagnostics.Stopwatch.Frequency,8:F0} us");
        }

        Stats.Clear();
    }
}
