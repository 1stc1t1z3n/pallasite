using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The horse's name: the sugar and the name go in one unit, 2 to 12 plain letters or digits, 30 days, another sugar renames, the end is told</summary>
public sealed class HorseNameTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const uint Sugar = TestServer.StackPotion; // the test table has no 39034: the option names a stackable item

    [Fact]
    public async Task TheName_CostsASugar_OnlyOnSuccess_Lasts30Days_AndEndsWithAMessageAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Horse.NameItem = Sugar };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("hname1", "HName1", ct);
        await using var _b = bot;
        var p = (PlayerEntity)server.Player("HName1");
        await server.OnTheTickAsync(() => p.GiveHorse(25));
        (Text? Why, int Sugars) Result(Text? why) => (why, p.Inventory.Items.Where(i => i.ItemId == Sugar).Sum(i => i.Count));

        // no sugar: refused
        Text? no = null;
        await server.OnTheTickAsync(async () => no = await p.NameHorseAsync("Rocket"));
        no.Should().Be(Texts.Horse.NameNoItem);

        await server.GiveItemAsync(p, Sugar, i => i.Count = 3);
        // too short, too long, a space or an accent: refused and the sugar stays
        foreach (var (name, why) in new[] { ("A", Texts.Horse.NameTooShort), ("Thirteen_chars", Texts.Horse.NameTooLong), ("Ab cd", Texts.Horse.NameBad), ("Ação", Texts.Horse.NameBad) })
        {
            Text? got = null;
            await server.OnTheTickAsync(async () => got = await p.NameHorseAsync(name));
            got.Should().Be(why, name);
        }

        await server.OnTheTickAsync(() => Result(null).Sugars.Should().Be(3));
        Text? done = null;
        await server.OnTheTickAsync(async () => done = await p.NameHorseAsync("Rocket"));
        done.Should().BeNull();
        var (name1, until1, sugars1) = await server.ReadAsync(() => (p.Player.HorseName, p.Player.HorseNameUntil, Result(null).Sugars));
        name1.Should().Be("Rocket");
        sugars1.Should().Be(2);
        until1!.Value.Should().BeCloseTo(DateTime.UtcNow.AddDays(30), TimeSpan.FromMinutes(5));
        p.ShownHorseName.Should().Be("Rocket");

        // another name costs another sugar and starts the 30 days again
        await server.OnTheTickAsync(() => p.Player.HorseNameUntil = DateTime.UtcNow.AddDays(3));
        await server.OnTheTickAsync(async () => done = await p.NameHorseAsync("Bolt"));
        done.Should().BeNull();
        p.Player.HorseName.Should().Be("Bolt");
        p.Player.HorseNameUntil!.Value.Should().BeCloseTo(DateTime.UtcNow.AddDays(30), TimeSpan.FromMinutes(5));
        await server.OnTheTickAsync(() => Result(null).Sugars.Should().Be(1));

        // the end: told, and the name goes
        await server.OnTheTickAsync(() => p.Player.HorseNameUntil = DateTime.UtcNow.AddHours(-1));
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Horse.NameEnded.Format(Language.Pt), Timeout, ct);
        p.Player.HorseName.Should().BeNull();
        p.ShownHorseName.Should().BeNull();
    }
}
