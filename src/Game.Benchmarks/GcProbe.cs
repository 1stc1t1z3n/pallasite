using System.Diagnostics;
using System.Diagnostics.Tracing;
using Game.Benchmarks.Benchmarks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Game.Benchmarks;

/// <summary>
/// `gcprobe &lt;crowd|mobcrowd|market&gt; [seconds]`: one scenario at the server's own 100 Hz for some seconds (60 by default) in the process as it is started, so that the
/// collector's settings come from the environment (DOTNET_gcServer, DOTNET_gcConcurrent, ...). It prints the time of a tick (mean, p50, p99, p99.9, max), the collector's stop-the-world
/// pauses (from the runtime's own events) and the memory. No crowd of bots: the cases are the benchmarks' own worlds.
/// </summary>
internal static class GcProbe
{
    /// <summary>
    /// `gcprobe sync`: how long a call that leaves the process runs on the caller's thread before it returns its task, for the sanctions' HTTP call with 1 to 20,000
    /// accounts, against a server of this process that answers after 30 ms.
    /// </summary>
    private static async Task<int> SyncAsync()
    {
#pragma warning disable CA2000 // a probe: the listener lives as long as the process
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync();
                _ = Task.Run(async () =>
                {
                    using var c = client;
                    var stream = c.GetStream();
                    var buffer = new byte[1 << 20];
                    var length = -1;
                    var read = 0;
                    while (true)
                    {
                        var n = await stream.ReadAsync(buffer.AsMemory(read));
                        if (n == 0) return;
                        read += n;
                        var text = System.Text.Encoding.ASCII.GetString(buffer, 0, read);
                        var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        if (end < 0) continue;
                        if (length < 0)
                        {
                            var at = text.IndexOf("Content-Length:", StringComparison.OrdinalIgnoreCase);
                            length = at < 0 ? 0 : int.Parse(text[(at + 15)..text.IndexOf("\r\n", at, StringComparison.Ordinal)].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                        }

                        if (read < end + 4 + length) continue;
                        await Task.Delay(30);
                        await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 2\r\n\r\n[]"));
                        (read, length) = (0, -1);
                    }
                });
            }
        });
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
        var service = new Pallasite.Game.Services.HttpSanctionService(http, new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        foreach (var count in new[] { 1, 100, 1_000, 5_000, 20_000 })
        {
            var ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToArray();
            var sync = new List<double>();
            var total = new List<double>();
            for (var i = 0; i < 40; i++)
            {
                var t0 = Stopwatch.GetTimestamp();
                var task = service.BlockedAmongAsync(ids);
                var spent = Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
                await task;
                if (i < 10) continue; // the first calls open the connection and compile
                sync.Add(spent);
                total.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            }

            sync.Sort();
            Console.WriteLine($"SYNCPROBE sanctions http, {count,6} accounts: before the task is returned p50 {sync[sync.Count / 2]:F0} us, max {sync[^1]:F0} us; whole call {total.Average():F0} ms");
        }

        listener.Stop();
#pragma warning restore CA2000
        return 0;
    }

    public static Task<int> RunAsync(string[] args) =>
        args is ["sync", ..] ? SyncAsync() : args is ["copy", ..] ? CopyAsync() : args is ["ctx", ..] ? ContextAsync() : Task.FromResult(Run(args));

    /// <summary>
    /// `gcprobe copy`: what one rebuild of the market's search copy costs on 20,000 listings, the whole one against the light one (10 listings sold and 10 new
    /// between two rebuilds): time, memory allocated, collections and the longest pause, and each query alone with its rows.
    /// </summary>
    /// <summary>
    /// `gcprobe ctx`: what a database context costs: a scope that resolves the market's repository (no query), the same with one trivial query (the database's
    /// clock), and the same query on a context that is kept, 300 times each, on the database of the environment.
    /// </summary>
    private static async Task<int> ContextAsync()
    {
        using var bench = new MarketTickBenchmark { Mode = MarketTickBenchmark.Load.Idle, Listings = 100 };
        bench.GlobalSetup();
        var scopes = bench.World.Get<IServiceScopeFactory>();
        const int Rounds = 300;

        async Task OneAsync(string name, Func<Task> body)
        {
            for (var i = 0; i < 20; i++) await body();
            var a = GC.GetTotalAllocatedBytes(true);
            var t0 = Stopwatch.GetTimestamp();
            for (var i = 0; i < Rounds; i++) await body();
            var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds / Rounds;
            Console.WriteLine($"CTXPROBE {name,-34}: {ms:F2} ms, {(GC.GetTotalAllocatedBytes(true) - a) / 1024d / Rounds:F0} KB each");
        }

        if (Environment.GetEnvironmentVariable("PALLASITE_BENCH_MYSQL") is { Length: > 0 } cs)
            await OneAsync("open a pooled connection + SELECT VERSION", async () =>
            {
                await using var connection = new MySqlConnector.MySqlConnection(cs);
                await connection.OpenAsync();
                await using var command = new MySqlConnector.MySqlCommand("SELECT VERSION()", connection);
                _ = await command.ExecuteScalarAsync();
            });

        await OneAsync("scope + resolve the repository", () =>
        {
            using var scope = scopes.CreateScope();
            _ = scope.ServiceProvider.GetRequiredService<Pallasite.Game.Persistence.MarketRepository>();
            return Task.CompletedTask;
        });
        await OneAsync("scope + repository + one query", async () =>
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<Pallasite.Game.Persistence.MarketRepository>().NowAsync();
        });
        await OneAsync("scope + repository + find by number", async () =>
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<Pallasite.Game.Persistence.MarketRepository>().FindAsync(1);
        });
        using var kept = scopes.CreateScope();
        var keptRepo = kept.ServiceProvider.GetRequiredService<Pallasite.Game.Persistence.MarketRepository>();
        await OneAsync("kept context + one query", () => keptRepo.NowAsync());
        await OneAsync("kept context + find by number", () => keptRepo.FindAsync(1));
        return 0;
    }

    private static async Task<int> CopyAsync()
    {
        using var bench = new MarketTickBenchmark { Mode = MarketTickBenchmark.Load.Idle, Listings = 20_000 };
        bench.GlobalSetup();
        var world = bench.World;
        var index = world.Get<Pallasite.Game.Market.MarketIndex>();
        var scopes = world.Get<IServiceScopeFactory>();
        using var pauses = new PauseListener();
        using var scope = scopes.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<Pallasite.Game.Persistence.IMarketRepository>();
        var db = scope.ServiceProvider.GetRequiredService<Pallasite.Game.Persistence.GameDbContext>();
        var max = Pallasite.Game.Market.MarketIndex.MaxIndexed;

        async Task ChangeAsync()
        {
            var old = await db.MarketListings.AsNoTracking().OrderBy(x => x.Number).Where(x => x.State == Pallasite.Game.Persistence.Entities.MarketState.Open).Take(10).ToListAsync();
            var numbers = old.Select(x => x.Number).ToList();
            await db.MarketListings.Where(x => numbers.Contains(x.Number)).ExecuteUpdateAsync(s => s.SetProperty(x => x.State, Pallasite.Game.Persistence.Entities.MarketState.Box));
            foreach (var x in old)
            {
                x.Number = 0;
                x.ItemId = Guid.NewGuid();
                db.MarketListings.Add(x);
            }

            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }

        var start = await repo.OnSaleAsync(max);
        var copy = await index.BuildAsync(start, repo);
        foreach (var kind in new[] { "full", "light" })
        {
            var ms = new List<double>();
            var alloc = new List<double>();
            var (c0, c1, c2) = (0, 0, 0);
            pauses.Clear();
            for (var i = 0; i < 30; i++)
            {
                await ChangeAsync();
                await Task.Delay(300);
                var a = GC.GetTotalAllocatedBytes(true);
                var g = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
                var t0 = Stopwatch.GetTimestamp();
                copy = kind == "full" ? await index.BuildAsync(await repo.OnSaleAsync(max), repo) : await index.LightAsync(copy, repo);
                ms.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                alloc.Add((GC.GetTotalAllocatedBytes(true) - a) / 1024d / 1024d);
                c0 += GC.CollectionCount(0) - g.Item1;
                c1 += GC.CollectionCount(1) - g.Item2;
                c2 += GC.CollectionCount(2) - g.Item3;
            }

            await Task.Delay(500);
            var list = pauses.Snapshot();
            list.Sort();
            ms.Sort();
            Console.WriteLine($"COPYPROBE {kind,5}: 30 rebuilds, {copy.Rows.Length} rows; time mean {ms.Average():F0} ms p50 {ms[15]:F0} max {ms[^1]:F0}; allocated {alloc.Average():F1} MB each; GCs {c0}/{c1}/{c2}, pauses {list.Count} longest {(list.Count == 0 ? 0 : list[^1]):F1} ms");
        }

        async Task<double> TimeAsync(Func<Task> call)
        {
            var t0 = Stopwatch.GetTimestamp();
            await call();
            return Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }

        var on = new List<Pallasite.Game.Persistence.Entities.MarketListing>();
        var tFull = 0d;
        var tNumbers = 0d;
        var tUsual = 0d;
        for (var i = 0; i < 5; i++)
        {
            tFull += await TimeAsync(async () => on = [.. await repo.OnSaleAsync(max)]);
            var list = new List<uint>();
            tNumbers += await TimeAsync(() => repo.OnSaleNumbersAsync(max, list));
            tUsual += await TimeAsync(() => repo.UsualPricesAsync([.. on.Select(x => x.Vnum).Distinct()], 10));
        }

        Console.WriteLine($"COPYPROBE queries (mean of 5): OnSaleAsync {tFull / 5:F0} ms for {on.Count} rows; OnSaleNumbersAsync {tNumbers / 5:F0} ms for {on.Count} numbers; UsualPricesAsync {tUsual / 5:F0} ms");
        return 0;
    }


    private static int Run(string[] args)
    {
        var seconds = args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 60;
        if (Environment.GetEnvironmentVariable("PALLASITE_BENCH_FULLCOPY") == "1") Pallasite.Game.Market.MarketIndex.FullEvery = TimeSpan.Zero; // every rebuild of the market copy is a whole one
        Action step;
        IDisposable world;
        switch (args.Length > 0 ? args[0] : "")
        {
            case "crowd":
                var crowd = new CrowdBenchmark();
                crowd.GlobalSetup();
                (step, world) = (crowd.Crowd_Tick, crowd);
                break;
            case "mobcrowd":
                var mobs = new MobCrowdAttackBenchmark { Motion = 1.4f };
                mobs.GlobalSetup();
                (step, world) = (mobs.MobCrowdAttack_Tick, mobs);
                break;
            case "market" or "marketoff" or "marketidle" or "marketsearch":
                var market = new MarketTickBenchmark
                {
                    Mode = args[0] switch { "marketoff" => MarketTickBenchmark.Load.Off, "marketidle" => MarketTickBenchmark.Load.Idle, "marketsearch" => MarketTickBenchmark.Load.Search, _ => MarketTickBenchmark.Load.Full },
                    Listings = 20_000,
                };
                market.GlobalSetup();
                (step, world) = (market.MarketTick, market);
                break;
            default:
                Console.WriteLine("gcprobe <crowd|mobcrowd|market|marketoff|marketidle|marketsearch> [seconds]");
                return 1;
        }

        using var pauses = new PauseListener();
        for (var i = 0; i < 500; i++) step(); // warm (compiler, caches)
        GC.Collect();
        Thread.Sleep(500); // the events of that collection arrive late
        pauses.Clear();
        var allocated = GC.GetTotalAllocatedBytes();
        var before = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration());
        var times = new double[seconds * 100];
        var next = Stopwatch.GetTimestamp();
        var every = Stopwatch.Frequency / 100;
        for (var i = 0; i < times.Length; i++)
        {
            var t0 = Stopwatch.GetTimestamp();
            step();
            times[i] = Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
            next += every;
            while (Stopwatch.GetTimestamp() < next) Thread.Sleep(0);
        }

        var spent = GC.GetTotalPauseDuration() - before.Item4;
        var list = pauses.Snapshot();
        Array.Sort(times);
        list.Sort();
        var info = GC.GetGCMemoryInfo();
        using var me = Process.GetCurrentProcess();
        double P(double[] a, double q) => a.Length == 0 ? 0 : a[Math.Min(a.Length - 1, (int)(a.Length * q))];
        var mb = 1024 * 1024d;
        Console.WriteLine($"GCPROBE {args[0]} {seconds}s tick us: mean {times.Average():F0} p50 {P(times, .5):F0} p99 {P(times, .99):F0} p99.9 {P(times, .999):F0} max {times[^1]:F0} | " +
                          $"GCs {GC.CollectionCount(0) - before.Item1}/{GC.CollectionCount(1) - before.Item2}/{GC.CollectionCount(2) - before.Item3}, pauses {list.Count} " +
                          $"total {spent.TotalMilliseconds:F0} ms p99 {P([.. list], .99):F1} longest {(list.Count == 0 ? 0 : list[^1]):F1} ms | " +
                          $"allocated {(GC.GetTotalAllocatedBytes() - allocated) / 1024 / 1024d / seconds:F1} MB/s, heap {info.HeapSizeBytes / mb:F0} MB committed {info.TotalCommittedBytes / mb:F0} MB workingset {me.WorkingSet64 / mb:F0} MB peak {me.PeakWorkingSet64 / mb:F0} MB private {me.PrivateMemorySize64 / mb:F0} MB");
        world.Dispose();
        return 0;
    }

    /// <summary>The time from the runtime's suspension of the threads to their restart, for each collection that stops them</summary>
    private sealed class PauseListener : EventListener
    {
        private readonly List<double> _ms = [];
        private long _begin;

        public void Clear()
        {
            lock (_ms) _ms.Clear();
        }

        public List<double> Snapshot()
        {
            lock (_ms) return [.. _ms];
        }

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, EventLevel.Informational, (EventKeywords)0x1);
        }

        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            lock (_ms)
            {
                if (e.EventName?.StartsWith("GCSuspendEEBegin", StringComparison.Ordinal) == true) _begin = e.TimeStamp.Ticks;
                else if (e.EventName?.StartsWith("GCRestartEEEnd", StringComparison.Ordinal) == true && _begin != 0)
                {
                    _ms.Add(TimeSpan.FromTicks(e.TimeStamp.Ticks - _begin).TotalMilliseconds);
                    _begin = 0;
                }
            }
        }
    }
}
