using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// Game:Periods (docs/design/events/event-periods.md): a period of the configuration begins and ends while the server runs (the
/// test moves its clock), and what drops in it drops only then
/// </summary>
public sealed class EventPeriodTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>A person of a period: there when the server starts inside it, one only where a spawn file has him already, gone after the days that follow its end</summary>
    [Fact]
    public async Task ThePersonOfAPeriod_StandsInTheWorldOnlyThenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const uint seller = Newcomer.Captain, atHome = Newcomer.Guard;
        var clock = new Clock { Now = new DateTimeOffset(2027, 10, 25, 12, 0, 0, TimeSpan.Zero) };
        var configuration = new Dictionary<string, string?>
        {
            ["Game:Periods:Dates:halloween:Start"] = "2027-10-25 00:00",
            ["Game:Periods:Dates:halloween:End"] = "2027-10-26 00:00",
        };
        foreach (var (i, person) in new[] { (0, seller), (1, atHome) })
        {
            configuration[$"Game:Periods:People:{i}:Period"] = "halloween";
            configuration[$"Game:Periods:People:{i}:Person"] = $"{person}";
            configuration[$"Game:Periods:People:{i}:Map"] = TestServer.MapName;
            configuration[$"Game:Periods:People:{i}:X"] = "600";
            configuration[$"Game:Periods:People:{i}:Y"] = "600";
            configuration[$"Game:Periods:People:{i}:DaysAfter"] = "1";
        }

        await using var server = new TestServer
        {
            Configuration = configuration,
            Npcs = [seller, atHome],
            DataFiles = new Dictionary<string, string> { [$"maps/{TestServer.MapName}/regen.txt"] = $"m\t602\t601\t0\t0\t0\t1\t10s\t100\t1\t{atHome}\n" },
            ReplaceServices = s => s.AddSingleton<TimeProvider>(clock),
        };
        await server.InitializeAsync();

        await server.WaitOnTheTickAsync(() => (Standing(seller), Standing(atHome)) == (1, 1), "a start inside the period places him", ct);
        clock.Now = new DateTimeOffset(2027, 10, 26, 12, 0, 0, TimeSpan.Zero);
        await Task.Delay(TimeSpan.FromSeconds(2.5), ct); // the periods look at the clock once a second
        await server.OnTheTickAsync(() => (Standing(seller), Standing(atHome)).Should().Be((1, 1), "he stays a day after the end"));
        clock.Now = new DateTimeOffset(2027, 10, 27, 12, 0, 0, TimeSpan.Zero);
        await server.WaitOnTheTickAsync(() => Standing(seller) == 0, "he is taken away", ct);
        await server.OnTheTickAsync(() => Standing(atHome).Should().Be(1, "the one of the spawn file is nobody's to take"));

        int Standing(uint person) => server.World.GetMapByName(TestServer.MapName)!.Entities.OfType<MonsterEntity>().Count(m => m.Proto.Id == person);
    }

    /// <summary>
    /// Two entries for one person at one spot put him there once: two that are alike, and two whose periods overlap, where he stays until the last one
    /// ends. One that a purge took is nobody's to take again
    /// </summary>
    [Fact]
    public async Task OnePersonAtOneSpot_StandsOnce_UntilTheLastOfItsPeriodsEndsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const uint twice = Newcomer.Captain, overlapping = Newcomer.Guard;
        var clock = new Clock { Now = new DateTimeOffset(2027, 10, 25, 12, 0, 0, TimeSpan.Zero) };
        var configuration = new Dictionary<string, string?>
        {
            ["Game:Periods:Dates:first:Start"] = "2027-10-25 00:00",
            ["Game:Periods:Dates:first:End"] = "2027-10-27 00:00",
            ["Game:Periods:Dates:second:Start"] = "2027-10-25 00:00",
            ["Game:Periods:Dates:second:End"] = "2027-10-29 00:00",
        };
        var entries = new[] { ("first", twice, 600), ("first", twice, 600), ("first", overlapping, 650), ("second", overlapping, 655) };
        foreach (var (i, (period, person, x)) in entries.Index())
        {
            configuration[$"Game:Periods:People:{i}:Period"] = period;
            configuration[$"Game:Periods:People:{i}:Person"] = $"{person}";
            configuration[$"Game:Periods:People:{i}:Map"] = TestServer.MapName;
            configuration[$"Game:Periods:People:{i}:X"] = $"{x}";
            configuration[$"Game:Periods:People:{i}:Y"] = "600";
        }

        await using var server = new TestServer
        {
            Configuration = configuration,
            Npcs = [twice, overlapping],
            ReplaceServices = s => s.AddSingleton<TimeProvider>(clock),
        };
        await server.InitializeAsync();

        await server.WaitOnTheTickAsync(() => (Standing(twice), Standing(overlapping)) == (1, 1), "each stands once", ct);
        await server.OnTheTickAsync(() =>
        {
            var map = server.World.GetMapByName(TestServer.MapName)!;
            map.DespawnEntity(map.Entities.OfType<MonsterEntity>().Single(m => m.Proto.Id == twice)); // as /purge does
        });

        clock.Now = new DateTimeOffset(2027, 10, 28, 12, 0, 0, TimeSpan.Zero);
        await Task.Delay(TimeSpan.FromSeconds(2.5), ct); // the periods look at the clock once a second
        await server.OnTheTickAsync(() => (Standing(twice), Standing(overlapping)).Should().Be((0, 1), "the second period holds him"));
        clock.Now = new DateTimeOffset(2027, 10, 30, 12, 0, 0, TimeSpan.Zero);
        await server.WaitOnTheTickAsync(() => Standing(overlapping) == 0, "the last period is over", ct);

        int Standing(uint person) => server.World.GetMapByName(TestServer.MapName)!.Entities.OfType<MonsterEntity>().Count(m => m.Proto.Id == person);
    }

    [Fact]
    public async Task TheBoxOfAPeriod_DropsOnlyInIt_AndEachPlayerIsToldInItsLanguageAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // Lisbon is an hour ahead of UTC on 25 October 2027
        var start = new DateTimeOffset(2027, 10, 24, 23, 0, 0, TimeSpan.Zero);
        var clock = new Clock { Now = start.AddSeconds(-1) };
        await using var server = new TestServer
        {
            Configuration = new Dictionary<string, string?>
            {
                ["Game:Periods:Dates:halloween:Start"] = "2027-10-25 00:00",
                ["Game:Periods:Dates:halloween:End"] = "2027-10-26 00:00",
                ["Game:Periods:Drops:0:Period"] = "halloween",
                ["Game:Periods:Drops:0:Item"] = $"{TestServer.Sword}",
                ["Game:Periods:Drops:0:Chance"] = "100",
                // the dog is level 1: never
                ["Game:Periods:Drops:1:Period"] = "halloween",
                ["Game:Periods:Drops:1:Item"] = $"{TestServer.Armour}",
                ["Game:Periods:Drops:1:Chance"] = "100",
                ["Game:Periods:Drops:1:MinLevel"] = "50",
                // the daily event points to the period
                ["Features:daily-event:Enabled"] = "true",
                ["Features:daily-event:ItemDropPercent"] = "100",
                ["Features:daily-event:Schedule:0:Minutes"] = "1440",
                ["Features:daily-event:Schedule:0:Period"] = "halloween",
            },
            ReplaceServices = s => s.AddSingleton<TimeProvider>(clock),
        };
        await server.InitializeAsync();
        server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!.Hp = 1;
        var (pt, _) = await server.EnterGameAsync("periodo1", "Periodo1", ct);
        await using var _ = pt;
        var (en, _) = await server.EnterGameAsync("periodo2", "Periodo2", ct);
        await using var __ = en;
        await en.ChatAsync("/language en", ct);
        await en.WaitForAsync<ChatOutcoming>(m => m.Message == "Language: English.", Timeout, ct);

        (await SwordsAfterOneMoreDogAsync()).Should().Be(0, "the period has not begun");

        clock.Now = start;
        await pt.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.NOTICE &&
            m.Message == "Começou um evento especial! Dura até 26/10 00:00.", Timeout, ct);
        await en.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.NOTICE &&
            m.Message == "A special event has begun! It lasts until 26/10 00:00.", Timeout, ct);
        await pt.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("Começou o evento!"), Timeout, ct);
        (await SwordsAfterOneMoreDogAsync()).Should().Be(1, "the period is on");

        clock.Now = start.AddDays(1);
        await pt.WaitForAsync<ChatOutcoming>(m => m.Message == "O evento especial acabou.", Timeout, ct);
        await en.WaitForAsync<ChatOutcoming>(m => m.Message == "The special event is over.", Timeout, ct);
        (await SwordsAfterOneMoreDogAsync()).Should().Be(1, "only the one of the period");
        pt.PacketLog.Select(x => x.Packet).OfType<GroundItemAdd>().Should().NotContain(g => g.ItemId == TestServer.Armour);

        // the swords the bot has seen on the ground so far, after one more kill
        async Task<int> SwordsAfterOneMoreDogAsync()
        {
            var player = server.Player("Periodo1");
            var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
            await pt.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
            await TestServer.KillAsync(pt, player, dog, ct);
            // the items of the kill come in its tick or the next; two answers of the server later they are here
            await pt.SyncAsync(ct);
            await pt.SyncAsync(ct);
            return pt.PacketLog.Select(x => x.Packet).OfType<GroundItemAdd>().Count(g => g.ItemId == TestServer.Sword);
        }
    }
}
