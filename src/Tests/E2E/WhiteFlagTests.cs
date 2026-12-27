using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The White Flag (docs/design/visibility.md): raised through the client's own packet</summary>
public sealed class WhiteFlagTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static async Task<(HeadlessClient Bot, PlayerEntity Player)> EnterAsync(TestServer server, string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        return (bot, (PlayerEntity)server.Player(name));
    }

    private static async Task<ItemUse> FlagAsync(TestServer server, HeadlessClient bot, PlayerEntity player, CancellationToken ct)
    {
        await server.GiveItemAsync(player, TestServer.WhiteFlag);
        var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.WhiteFlag, Timeout, ct);
        return new ItemUse { Window = bag.Window, Position = bag.Position };
    }

    private static async Task<(bool Hidden, int Flags)> StateAsync(TestServer server, PlayerEntity player)
    {
        var state = (Hidden: false, Flags: 0);
        await server.OnTheTickAsync(() => state = (player.Hidden, player.Inventory.Items.Where(i => i.ItemId == TestServer.WhiteFlag).Sum(i => i.Count)));
        return state;
    }

    [Fact]
    public async Task TheFlag_HidesHim_TheMonsterForgetsHimForGood_AndHisOwnHitEndsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, player) = await EnterAsync(server, "Branco", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("olhos", "Olhos", ct);
        await using var _b = b;
        await b.WaitForAsync<SpawnCharacter>(s => s.Vid == player.Vid, Timeout, ct);
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 300, player.PositionY); // it does not attack first
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => dog.Damage(player, EDamageType.NORMAL, 1));
        await TestServer.WaitUntilAsync(() => Task.FromResult(dog.Target == player), "the dog goes after him", ct);
        var use = await FlagAsync(server, a, player, ct);
        await server.GiveItemAsync(player, TestServer.WhiteFlag);

        await a.SendAsync(use, ct);

        await b.WaitForAsync<RemoveCharacter>(r => r.Vid == player.Vid, Timeout, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(dog.Target != player), "the dog lets him go", ct);
        await TestServer.WaitUntilAsync(async () => await StateAsync(server, player) == (true, 1), "one of the two flags is spent", ct); // after its write

        // his own hit shows him; the dog, which he has not hit again, is left out of it
        var other = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == other.Vid, Timeout, ct);
        await a.AttackAsync(other.Vid, ct);
        await b.WaitForAsync<SpawnCharacter>(s => s.Vid == player.Vid, Timeout, ct);
        (await StateAsync(server, player)).Hidden.Should().BeFalse();
        await Task.Delay(700, ct);
        await server.OnTheTickAsync(() => dog.Target.Should().NotBe(player, "it forgot him: showing again brings nothing back"));

        // and the next flag has to wait
        var second = await a.WaitForAsync<SetItem>(i => i.ItemId == TestServer.WhiteFlag && i.Position != use.Position, Timeout, ct);
        await a.SendAsync(new ItemUse { Window = second.Window, Position = second.Position }, ct);
        var wait = Texts.Items.FlagWait.Format(player.Language, "");
        await a.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith(wait[..wait.IndexOf(' ', StringComparison.Ordinal)], StringComparison.Ordinal), Timeout, ct);
        (await StateAsync(server, player)).Should().Be((false, 1), "kept");
    }

    [Fact]
    public async Task TwoFlagsAtOnce_SpendOne_AndTheWaitOutlivesALogoutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (first, player) = await EnterAsync(server, "Duas", ct);
        var use = await FlagAsync(server, first, player, ct);
        await server.GiveItemAsync(player, TestServer.WhiteFlag);
        var second = await first.WaitForAsync<SetItem>(i => i.ItemId == TestServer.WhiteFlag && i.Position != use.Position, Timeout, ct);
        var other = new ItemUse { Window = second.Window, Position = second.Position };

        await first.SendAsync(use, ct);
        await first.SendAsync(other, ct);

        await first.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Items.EffectAlreadyActive.Format(player.Language), Timeout, ct);
        await TestServer.WaitUntilAsync(async () => (await StateAsync(server, player)).Flags == 1, "one is spent", ct);
        await first.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Duas") is null), "saved and gone", ct);
        var (bot, again) = await EnterAsync(server, "Duas", ct);
        await using var _bot = bot;

        var kept = await server.ReadAsync(() => again.Inventory.Items.Single(i => i.ItemId == TestServer.WhiteFlag));
        await bot.SendAsync(new ItemUse { Window = kept.Window, Position = (ushort)kept.Position }, ct);

        var wait = Texts.Items.FlagWait.Format(again.Language, "");
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith(wait[..wait.IndexOf(' ', StringComparison.Ordinal)], StringComparison.Ordinal), Timeout, ct);
        (await StateAsync(server, again)).Should().Be((false, 1), "kept: the wait was saved");
    }

    [Fact]
    public async Task InADuel_TheFlagIsRefused_AndKeptAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, player) = await EnterAsync(server, "Duelista", ct);
        await using var _a = a;
        var (b, rival) = await EnterAsync(server, "Rival", ct);
        await using var _b = b;
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == rival.Vid, Timeout, ct);
        await a.ChatAsync("/pvp Rival", ct);
        await b.WaitForAsync<Pvp>(p => p.Mode == 1, Timeout, ct);
        await b.ChatAsync("/pvp Duelista", ct);
        await a.WaitForAsync<Pvp>(p => p.Mode == 2, Timeout, ct);
        var use = await FlagAsync(server, a, player, ct);

        await a.SendAsync(use, ct);

        await a.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Items.FlagNotNow.Format(player.Language), Timeout, ct);
        (await StateAsync(server, player)).Should().Be((false, 1));
    }
}
