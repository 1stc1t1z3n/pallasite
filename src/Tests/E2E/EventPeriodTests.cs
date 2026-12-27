using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API;
using Pallasite.Game.Services;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// Game:Periods (docs/design/event-periods.md): a period of the configuration begins and ends while the server runs (the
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
