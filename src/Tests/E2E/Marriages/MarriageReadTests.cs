using System.Data.Common;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A player's pair is read after he has entered: until then nothing takes him for unmarried (docs/design/social/marriage.md)</summary>
public sealed class MarriageReadTests
{
    private const uint OldLady = 101, Guardian = 102, Wedding = TestServer.UselessItem, Ring = TestServer.StrengthFood;

    /// <summary>Holds the reads of the pairs while <see cref="Held"/> is set, or fails the next one</summary>
    private sealed class Reads : DbCommandInterceptor
    {
        public volatile TaskCompletionSource? Held;
        public int FailNext;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.Contains("FROM \"Marriages\"", StringComparison.Ordinal)) return result;
            if (Interlocked.Exchange(ref FailNext, 0) == 1) throw new InvalidOperationException("the test fails this read");
#pragma warning disable VSTHRD003 // the test completes it
            if (Held is { } held) await held.Task;
#pragma warning restore VSTHRD003
            return result;
        }
    }

    private static string Pt(Text text) => text.Format(Language.Pt);

    private static async Task<TestServer> StartAsync(Reads reads)
    {
        var server = new TestServer
        {
            GameSettings = o =>
            {
                o.Marriage.Enabled = true;
                o.Marriage.EngagementRing = Ring;
                o.Marriage.WeddingRing = Wedding;
                o.Marriage.OldLadyNpcs = [OldLady];
                o.Marriage.GuardianNpcs = [Guardian];
            },
            ReplaceServices = services => services.AddSingleton<IInterceptor>(reads)
        };
        await server.InitializeAsync();
        return server;
    }

    [Fact]
    public async Task UntilThePairIsRead_NothingTakesHimForUnmarriedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var reads = new Reads();
        await using var server = await StartAsync(reads);
        var (a, _) = await server.EnterGameAsync("lida", "Lida", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("lidb", "Lidb", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Lida"), (PlayerEntity)server.Player("Lidb"));
        var lady = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY, asId: OldLady);
        var guardian = server.SpawnGuard(101, TestServer.StartX - 300, TestServer.StartY, asId: Guardian);
        await server.WaitOnTheTickAsync(() => pa.Map?.GetEntity(lady.Vid) is not null && pa.Map.GetEntity(guardian.Vid) is not null, "the two on the map", ct);
        await server.GiveItemAsync(pa, Wedding);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.Marriages.Add(Marriage.Engage(pa.Player.Id, pb.Player.Id, DateTime.UtcNow.AddDays(-2)));
            db.MarriageRefunds.Add(new MarriageRefund { PlayerId = pa.Player.Id, Yang = 100 });
            await db.SaveChangesAsync(ct);
        }

        // as at an entry, with the read of the pair held back
        var service = server.Services.GetRequiredService<MarriageService>();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = Task.CompletedTask;
        var gold = 0u;
        await server.OnTheTickAsync(() =>
        {
            gold = pa.Player.Gold;
            MarriageService.Leave(pa);
            reads.Held = held;
            reading = service.EnterAsync(pa);
        });

        async Task RefusedAsync(Func<Task> ask)
        {
            await a.SyncAsync(ct);
            var mark = a.PacketLog.Count;
            await ask();
            await server.WaitOnTheTickAsync(() => a.PacketLog.Skip(mark).Any(e => !e.Sent && e.Packet switch
            {
                QuestScript s => s.Source.Contains(Pt(Texts.Marriage.NotReadYet), StringComparison.Ordinal),
                ChatOutcoming m => m.Message == Pt(Texts.Marriage.NotReadYet),
                _ => false
            }), "told to try again", ct);
            await a.AnswerQuestAsync(0, ct); // closes the window, when there is one
        }

        // the Old Lady, the guardian, the Wedding Ring
        await RefusedAsync(() => a.SendAsync(new ClickNpc { Vid = lady.Vid }, ct));
        await RefusedAsync(() => a.SendAsync(new ClickNpc { Vid = guardian.Vid }, ct));
        await RefusedAsync(() => server.OnTheTickAsync(() => pa.UseWeddingRing()));

        // the ring handed in, and what is owed: nothing moves
        await server.OnTheTickAsync(async () =>
        {
            (await pa.HandInRingAsync(service.Options, service.Now)).Should().Be(PlayerEntity.PairOutcome.Unavailable);
            await service.SettleAsync(pa);
            (pa.Inventory.Items.Count(i => i.ItemId == Wedding), pa.Player.Gold).Should().Be((1, gold));
        });

        held.SetResult();
        await server.WaitOnTheTickAsync(() => pa.MarriageRead && pa.Marriage is not null, "the pair is read", ct);
#pragma warning disable VSTHRD003 // the test started it
        await reading;
#pragma warning restore VSTHRD003
    }

    [Fact]
    public async Task AReadThatFails_IsTriedAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var reads = new Reads();
        await using var server = await StartAsync(reads);
        var (a, _) = await server.EnterGameAsync("falha", "Falha", ct);
        await using var _a = a;
        var pa = (PlayerEntity)server.Player("Falha");
        var service = server.Services.GetRequiredService<MarriageService>();
        await server.WaitOnTheTickAsync(() => pa.MarriageRead, "the first read", ct);

        await server.OnTheTickAsync(() =>
        {
            MarriageService.Leave(pa);
            reads.FailNext = 1;
            return service.EnterAsync(pa);
        });
        await server.OnTheTickAsync(() => pa.MarriageRead.Should().BeFalse());
        server.Logs.Should().Contain(l => l.Contains("could not be read", StringComparison.Ordinal));

        await Task.Delay(TimeSpan.FromSeconds(9), ct);
        await server.WaitOnTheTickAsync(() => pa.MarriageRead, "the read tried again", ct);
    }
}
