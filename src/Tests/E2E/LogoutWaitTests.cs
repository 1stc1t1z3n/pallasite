using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.World;
using Pallasite.Game.Quest;
using Pallasite.Game.World;
using Pallasite.Core.Packets;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The wait before a log out, a change of character and a quit (docs/design/logout-wait.md), with the numbers of a new server</summary>
public sealed class LogoutWaitTests
{
    private static readonly TimeSpan Timeout = TestServer.ConditionTimeout;

    private static async Task<TestServer> ServerAsync()
    {
        var server = new TestServer { GameSettings = o => o.Logout = new() };
        await server.InitializeAsync();
        return server;
    }

    private static Task<ChatOutcoming> SaidAsync(HeadlessClient bot, PlayerEntity player, Text text, CancellationToken ct,
        params object[] args) =>
        bot.WaitForAsync<ChatOutcoming>(c => c.Message == text.Format(player.Language, args), Timeout, ct);

    private static bool Gone(TestServer server, string name) => server.World.GetPlayer(name) is null;

    [Fact]
    public async Task LoggingOut_CountsThreeSeconds_AndAskingAgainCancelsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("espera", "Espera", ct);
        await using var _bot = bot;
        var player = (PlayerEntity)server.Player("Espera");

        await bot.ChatAsync("/quit", ct);
        await SaidAsync(bot, player, Texts.Commands.LeavingIn, ct, 3);
        await bot.ChatAsync("/logout", ct); // any of the three cancels
        await SaidAsync(bot, player, Texts.Commands.LeaveCancelled, ct);
        await Task.Delay(TimeSpan.FromSeconds(4), ct);
        await server.OnTheTickAsync(() => Gone(server, "Espera").Should().BeFalse("cancelled"));

        var asked = System.Diagnostics.Stopwatch.StartNew();
        await bot.ChatAsync("/phase_select", ct);
        await SaidAsync(bot, player, Texts.Commands.LeavingIn, ct, 1);
        await bot.WaitForAsync<Characters>(null, Timeout, ct);
        asked.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(2.5));
        await server.OnTheTickAsync(() => Gone(server, "Espera").Should().BeTrue());
    }

    [Fact]
    public async Task AFinishedLogOut_ArrivesAsTheClosePhase_BeforeTheSocketClosesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("fecho", "Fecho", ct);
        await using var _bot = bot;

        await bot.ChatAsync("/logout", ct);

        await bot.WaitForAsync<GcPhase>(p => p.Phase == EPhase.UNKNOWN, Timeout, ct);
        await server.WaitOnTheTickAsync(() => Gone(server, "Fecho"), "gone", ct);
    }

    [Fact]
    public async Task APlainHit_CancelsTheWait_AndInAFightItIsTenSecondsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("luta", "Luta", ct);
        await using var _bot = bot;
        var player = (PlayerEntity)server.Player("Luta");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);

        await bot.ChatAsync("/logout", ct);
        await SaidAsync(bot, player, Texts.Commands.LeavingIn, ct, 3);
        await bot.AttackAsync(dog.Vid, ct);
        await SaidAsync(bot, player, Texts.Commands.LeaveCancelledByHit, ct);

        await bot.ChatAsync("/logout", ct);
        await SaidAsync(bot, player, Texts.Commands.LeavingIn, ct, 10);
        await server.OnTheTickAsync(() => Gone(server, "Luta").Should().BeFalse());
    }

    [Fact]
    public async Task ATradeOpenedDuringTheCount_CancelsItAtItsEndAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("tarde1", "Tarde1", ct);
        await using var _bot = bot;
        var (other, _) = await server.EnterGameAsync("tarde2", "Tarde2", ct);
        await using var _other = other;
        var player = (PlayerEntity)server.Player("Tarde1");
        var partner = server.Player("Tarde2");
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == partner.Vid, Timeout, ct);
        await bot.ChatAsync("/logout", ct);
        await SaidAsync(bot, player, Texts.Commands.LeavingIn, ct, 3);

        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = partner.Vid }, ct);

        await SaidAsync(bot, player, Texts.Commands.LeaveBusy, ct);
        await server.OnTheTickAsync(() =>
        {
            Gone(server, "Tarde1").Should().BeFalse();
            player.Trade.Should().NotBeNull("the trade goes on");
        });
    }

    [Fact]
    public async Task WithATradeOpen_TheWaitDoesNotStartAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("troca1", "Troca1", ct);
        await using var _bot = bot;
        var (other, _) = await server.EnterGameAsync("troca2", "Troca2", ct);
        await using var _other = other;
        var player = (PlayerEntity)server.Player("Troca1");
        var partner = server.Player("Troca2");
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == partner.Vid, Timeout, ct);
        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = partner.Vid }, ct);
        await server.WaitOnTheTickAsync(() => player.Trade is not null, "the trade is open", ct);

        await bot.ChatAsync("/logout", ct);

        await SaidAsync(bot, player, Texts.Commands.LeaveBusy, ct);
        await server.OnTheTickAsync(() => Gone(server, "Troca1").Should().BeFalse());
    }

    [Fact]
    public async Task ATradeAnotherOpened_AndHeOnlyClosed_StartsNoWaitForHim_ButDoesForTheOneWhoAskedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("pede1", "Pede1", ct);
        await using var _bot = bot;
        var (other, _) = await server.EnterGameAsync("pede2", "Pede2", ct);
        await using var _other = other;
        var asked = (PlayerEntity)server.Player("Pede1");
        var asker = (PlayerEntity)server.Player("Pede2");
        await other.WaitForAsync<SpawnCharacter>(s => s.Vid == asked.Vid, Timeout, ct);
        await other.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = asked.Vid }, ct);
        await server.WaitOnTheTickAsync(() => asked.Trade is not null, "the trade is open", ct);
        await Task.Delay(TimeSpan.FromMilliseconds(500), ct); // the window stays open over a few ticks
        await bot.ChatAsync("/logout", ct); // refused while it is open, and that starts no wait either
        await SaidAsync(bot, asked, Texts.Commands.LeaveBusy, ct);
        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Cancel }, ct);
        await server.WaitOnTheTickAsync(() => asked.Trade is null, "the trade is closed", ct);

        await bot.ChatAsync("/logout", ct);
        await other.ChatAsync("/logout", ct);

        await SaidAsync(bot, asked, Texts.Commands.LeavingIn, ct, 3);
        await other.WaitForAsync<ChatOutcoming>(c => Enumerable.Range(8, 3).Any(n => c.Message == Texts.Commands.LeaveAfterWindow.Format(asker.Language, n)), Timeout, ct);
    }

    [Fact]
    public async Task ATradeAskedOfSomebodyWhoIsLeaving_IsRefused_AndHeLeavesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("saida1", "Saida1", ct);
        await using var _bot = bot;
        var (other, _) = await server.EnterGameAsync("saida2", "Saida2", ct);
        await using var _other = other;
        var leaver = (PlayerEntity)server.Player("Saida1");
        var asker = (PlayerEntity)server.Player("Saida2");
        await other.WaitForAsync<SpawnCharacter>(s => s.Vid == leaver.Vid, Timeout, ct);
        await bot.ChatAsync("/logout", ct);
        await SaidAsync(bot, leaver, Texts.Commands.LeavingIn, ct, 3);

        await other.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = leaver.Vid }, ct);

        await SaidAsync(other, asker, Texts.Trade.OtherBusy, ct, "Saida1");
        await server.WaitOnTheTickAsync(() => Gone(server, "Saida1"), "he left", ct);
    }

    [Theory]
    [InlineData(EDamageType.POISON, 3)]
    [InlineData(EDamageType.FIRE, 3)]
    [InlineData(EDamageType.NORMAL_RANGE, 10)]
    public async Task ABite_CountsForNoFight_AndAHitTakenDoesAsync(EDamageType taken, int wait)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("alvo" + wait + (int)taken, "Alvo" + (int)taken, ct);
        await using var _bot = bot;
        var player = (PlayerEntity)server.Player("Alvo" + (int)taken);
        await server.OnTheTickAsync(() =>
        {
            var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 2000, player.PositionY);
            player.Damage(dog, taken, 1);
        });

        await bot.ChatAsync("/logout", ct);

        // the first line of the count: a long count says the short numbers too, later
        var first = await bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Commands.LeavingIn.Format(player.Language, 3) || c.Message == Texts.Commands.LeavingIn.Format(player.Language, 10), Timeout, ct);
        first.Message.Should().Be(Texts.Commands.LeavingIn.Format(player.Language, wait));
    }

    [Theory]
    [InlineData("shop")]
    [InlineData("alchemist")]
    [InlineData("brewing")]
    [InlineData("smelting")]
    public async Task ACraftingDialog_StopsTheWait_AndSoDoTheSecondsAfterItAsync(string window)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("obra" + window, "Obra" + window, ct);
        await using var _bot = bot;
        var player = (PlayerEntity)server.Player("Obra" + window);
        await server.OnTheTickAsync(() => player.CurrentQuest = window switch
        {
            "alchemist" => player.GetQuestInstance<AlchemistQuest>(),
            "brewing" => player.GetQuestInstance<BrewingQuest>(),
            "smelting" => player.GetQuestInstance<GuildAlchemistQuest>(),
            _ => null,
        });
        if (window == "shop")
        {
            var keeper = server.SpawnGuard(101, player.PositionX + 200, player.PositionY);
            var shop = new Shop(server.Services.GetRequiredService<IItemManager>(), NullLogger.Instance);
            await server.WaitOnTheTickAsync(() => player.Map!.GetEntity(keeper.Vid) is not null, "the keeper is there", ct);
            await server.OnTheTickAsync(() =>
            {
                shop.Open(player, keeper.Vid);
                player.Shop.Should().NotBeNull("the window is open");
            });
        }
        else
        {
            await bot.ChatAsync("/logout", ct);
            await SaidAsync(bot, player, Texts.Commands.LeaveBusy, ct);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(500), ct); // the window stays open over a few ticks
        await server.OnTheTickAsync(() =>
        {
            player.CurrentQuest = null;
            player.Shop?.Close(player);
        });

        await bot.ChatAsync("/logout", ct);

        await bot.WaitForAsync<ChatOutcoming>(c => Enumerable.Range(8, 3).Any(n => c.Message == Texts.Commands.LeaveAfterWindow.Format(player.Language, n)), Timeout, ct);
        await Task.Delay(TimeSpan.FromSeconds(10), ct);
        await bot.ChatAsync("/logout", ct);
        await SaidAsync(bot, player, Texts.Commands.LeavingIn, ct, 3);
    }
}
