using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The menu of a person with several events is an old talk: a click ends it and begins the new one, and no option that is not offered locks the player</summary>
public sealed class NpcMenuTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task ANotOfferedOptionOnTheMenu_ThenAClickOnTheSameAndOnAnotherPerson_BothAnswerAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("menu1", "Menu1", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Menu1");
        var events = server.Services.GetRequiredService<GameEventManager>();
        var first = 0;
        var second = 0;
        var other = 0;
        events.RegisterNpcClickEvent("E2E menu one", 20354, (_, _) => { Interlocked.Increment(ref first); return Task.CompletedTask; });
        events.RegisterNpcClickEvent("E2E menu two", 20354, (_, _) => { Interlocked.Increment(ref second); return Task.CompletedTask; });
        events.RegisterNpcClickEvent("E2E single", 20355, (_, _) => { Interlocked.Increment(ref other); return Task.CompletedTask; });
        var many = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, 20354);
        var one = server.SpawnGuard(TestServer.WildDog, player.PositionX - 100, player.PositionY, 20355);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == many.Vid, Timeout, ct);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == one.Vid, Timeout, ct);

        await bot.SendAsync(new ClickNpc { Vid = many.Vid }, ct);
        await bot.ReadQuestAsync(Timeout, ct); // the menu
        await bot.AnswerQuestAsync(9, ct); // an option that is not offered
        await Task.Delay(300, ct);
        player.CurrentQuest.Should().BeOfType<InternalQuest>("the menu stays: the option does nothing");

        await bot.SendAsync(new ClickNpc { Vid = many.Vid }, ct); // the same person: the old menu ends, a new one is shown
        await bot.ReadQuestAsync(Timeout, ct);
        await Task.Delay(300, ct);
        player.CurrentQuest.Should().BeOfType<InternalQuest>("one menu, the new one");

        await bot.SendAsync(new ClickNpc { Vid = one.Vid }, ct); // another person answers too
        await TestServer.WaitUntilAsync(() => Task.FromResult(Volatile.Read(ref other) == 1), "the other person answered", Timeout, ct);
        player.CurrentQuest.Should().BeNull();

        await bot.SendAsync(new ClickNpc { Vid = many.Vid }, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(Volatile.Read(ref first) == 1), "the first event runs", Timeout, ct);
        Volatile.Read(ref second).Should().Be(0);
    }

    /// <summary>The client answers Esc with the last choice: it must be a way out that runs nothing</summary>
    [Fact]
    public async Task TheLastChoiceOfTheMenu_IsClose_AndItEndsTheTalkWithNoEventAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("menu2", "Menu2", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Menu2");
        var events = server.Services.GetRequiredService<GameEventManager>();
        var ran = 0;
        events.RegisterNpcClickEvent("E2E close one", 20356, (_, _) => { Interlocked.Increment(ref ran); return Task.CompletedTask; });
        events.RegisterNpcClickEvent("E2E close two", 20356, (_, _) => { Interlocked.Increment(ref ran); return Task.CompletedTask; });
        var many = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, 20356);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == many.Vid, Timeout, ct);

        await bot.SendAsync(new ClickNpc { Vid = many.Vid }, ct);
        var menu = await bot.ReadQuestAsync(Timeout, ct);
        menu.Choices.Should().HaveCount(3, "the two events and the way out");
        menu.Choices[^1].Should().Be(Pallasite.Game.Texts.Quests.Close.Format(player.Language));

        await bot.AnswerQuestAsync((byte)(menu.Choices.Count - 1), ct); // what Esc sends
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.CurrentQuest is null), "the talk ended", Timeout, ct);
        await Task.Delay(300, ct);
        Volatile.Read(ref ran).Should().Be(0, "Close runs no event");
        player.CurrentQuest.Should().BeNull();
    }
}
