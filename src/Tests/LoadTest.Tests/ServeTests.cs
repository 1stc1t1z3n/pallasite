using System.Globalization;
using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Shop;
using Pallasite.LoadTest;
using Xunit;
using Client = Pallasite.HeadlessClient.HeadlessClient;

namespace LoadTest.Tests;

public class ServeTests
{
    [Fact]
    public async Task StartAsync_ThatFails_LeavesNoFolderBehindAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        using var taken = new TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        var port = ((IPEndPoint)taken.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
        // 7 dogs: no other test asks for that many, so a folder with 7 lines of them is this start's
        var o = Options.Parse(["--bots", "1", "--monsters", "7", "--port", "0", "--game-port", port]);

        static string[] Folders() => Directory.GetDirectories(Path.GetTempPath(), "qc-loadtest-*");
        var before = Folders(); // what other runs left, or are using
        var start = () => Serve.StartAsync(o).WaitAsync(TimeSpan.FromSeconds(90), ct);

        await start.Should().ThrowAsync<Exception>();
        Folders().Except(before)
            .Select(x => Path.Combine(x, "maps", "metin2_map_a1", "regen.txt"))
            .Where(x => File.Exists(x) && File.ReadLines(x).Count() == 7).Should().BeEmpty();
    }

    /// <summary>
    /// The "serve" child waited for the exact text of a log line; when the line changed, every run timed out after a
    /// minute. Now it waits for IServerBase.Listening: it starts whatever the logs say, and a bot finds the dogs of
    /// regen.txt and the shop every dog opens (S2-29).
    /// </summary>
    [Fact]
    public async Task StartAsync_ListensAndABotFindsTheDogsAndTheShopAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var o = Options.Parse(["--bots", "1", "--monsters", "3", "--port", "0", "--game-port", "0"]);
        // another server of this process first, as another test may start: its click event made the dog's click a
        // choice of two, with no shop, whichever test ran first
        await Serve.StopAsync(await Serve.StartAsync(o).WaitAsync(TimeSpan.FromSeconds(50), ct));
        var server = await Serve.StartAsync(o).WaitAsync(TimeSpan.FromSeconds(50), ct);
        try
        {
            await using var bot = await Client.ConnectAsync(new IPEndPoint(IPAddress.Loopback, server.AuthPort),
                new IPEndPoint(IPAddress.Loopback, server.GamePort), o.Prefix + "0", o.Password,
                cancellationToken: ct);
            await bot.CreateOrSelectCharacterAsync("Lt0", EPlayerClassGendered.WARRIOR_MALE, ct);
            await bot.EnterGameAsync(ct);

            var dog = await bot.WaitForAsync<SpawnCharacter>(s => s.CharacterType == EEntityType.MONSTER,
                Client.DefaultTimeout, ct);
            // the shop opens from 1000 units at most, and the dogs spawn up to 1500 from the start
            await bot.MoveToAsync(dog.PositionX + 100, dog.PositionY, ct);
            // Both run on the tick, in order, but the move only changes the position in the map's update, after the
            // queues are drained: a click drained in the same tick as the move still sees the player at the start, and
            // the shop stays shut. The server says when it has the bot there.
            var game = server.Host.Services.GetRequiredService<IGameServer>();
            // Near is enough (the shop opens from 1000 units, the bot waits 100 from the dog): the exact cell may never
            // come, because a walk can end short of it (a push, a hit, a refused step). The walk is asked again
            // each second the bot is not there, and a busy machine gets time: the tick it is on is slow, not the walk.
            using var arrived = CancellationTokenSource.CreateLinkedTokenSource(ct);
            arrived.CancelAfter(Client.DefaultTimeout * 6);
            var asked = Environment.TickCount64;
            while (!game.Connections.Any(c => c.Player is { Name: "Lt0" } p &&
                                             Math.Abs(p.PositionX - (dog.PositionX + 100)) <= 150 && Math.Abs(p.PositionY - dog.PositionY) <= 150))
            {
                await Task.Delay(10, arrived.Token);
                if (Environment.TickCount64 - asked < 1000) continue;
                asked = Environment.TickCount64;
                await bot.MoveToAsync(dog.PositionX + 100, dog.PositionY, arrived.Token);
            }

            await bot.SendAsync(new ClickNpc { Vid = dog.Vid }, ct);
            var open = await bot.WaitForAsync<ShopOpen>(s => s.Vid == dog.Vid, Client.DefaultTimeout * 3, ct);
            var offer = open.Items.First(i => i is { ItemId: not 0 });
            offer.ItemId.Should().Be(Serve.Sword);

            await bot.SendAsync(new ShopBuy { Position = offer.Position, Count = 1 }, ct);
            await bot.WaitForAsync<SetItem>(i => i.ItemId == Serve.Sword, Client.DefaultTimeout, ct);
        }
        finally
        {
            await Serve.StopAsync(server);
        }
    }

    /// <summary>The war's measurement runs from the open to round two, with every bot arriving</summary>
    [Fact]
    public async Task TheWarMeasurement_RunsToRoundTwoWithEveryBotAsync()
    {
        var o = Options.Parse(["--bots", "6", "--ground-monsters", "5", "--land-monsters", "5", "--fight-seconds", "3", "--idle-seconds", "1"]);
        (await WarRun.RunAsync(o with { War = true })).Should().Be(0);
    }

    /// <summary>
    /// A bot kills a dog with no hit left unanswered (S2-29): every hit waits HeadlessClient.AttackInterval (the
    /// server's IsSpeedHack refuses one under 294 ms, which a hit sent on the DamageInfo is on localhost), the first
    /// waits until the bot has run to the dog, and the CharacterDead of the last is read before another hit goes out.
    /// </summary>
    [Fact]
    public async Task FightAsync_KillsADogWithNoUnansweredHitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var o = Options.Parse(["--bots", "1", "--monsters", "1", "--port", "0", "--game-port", "0"]);
        var server = await Serve.StartAsync(o).WaitAsync(TimeSpan.FromSeconds(50), ct);
        try
        {
            await using var client = await Client.ConnectAsync(new IPEndPoint(IPAddress.Loopback, server.AuthPort),
                new IPEndPoint(IPAddress.Loopback, server.GamePort), o.Prefix + "0", o.Password,
                cancellationToken: ct);
            var character = await client.CreateOrSelectCharacterAsync("Lt0", EPlayerClassGendered.WARRIOR_MALE, ct);
            await client.EnterGameAsync(ct);
            var dog = await client.WaitForAsync<SpawnCharacter>(s => s.CharacterType == EEntityType.MONSTER,
                Client.DefaultTimeout, ct);

            var bot = new LoadRun.Bot(0) { Client = client, Position = (character.PositionX, character.PositionY) };
            for (var fight = 0; fight < 5 && bot.Kills == 0; fight++)
            {
                bot.Monsters[dog.Vid] = (dog.PositionX, dog.PositionY);
                await LoadRun.FightAsync(bot, new Random(0), ct);
            }

            bot.Kills.Should().Be(1, $"hits {bot.Hits}, misses {bot.Misses}, fights {bot.Fights}");
            bot.Misses.Should().Be(0, "every hit at the player's pace gets its DamageInfo");
        }
        finally
        {
            await Serve.StopAsync(server);
        }
    }
}
