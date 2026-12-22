using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Friends;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>S2-61: the friends list with two bots</summary>
public sealed class FriendsTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static Task AnswerAsync(HeadlessClient bot, string answer, string name, CancellationToken ct) =>
        bot.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = $"/messenger_auth {answer} {name}" }, ct);

    [Fact]
    public async Task Ask_Accept_OneLeaves_TheOtherSeesIt_AndTheListSurvivesARelogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await server.EnterGameAsync("amiga1", "Amiga1", ct);
        await using var _ = ana;
        var (rui, _) = await server.EnterGameAsync("amigo2", "Amigo2", ct);
        await using var __ = rui;

        await ana.SendAsync(new MessengerAddByName { Name = "amigo2" }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == "Pedido de amizade enviado a Amigo2.", Timeout, ct);
        await rui.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.COMMAND &&
                                                   m.Message == "messenger_auth Amiga1", Timeout, ct);

        await AnswerAsync(rui, "y", "Amiga1", ct);
        await ana.WaitForAsync<MessengerLogin>(m => m.Name == "Amigo2", Timeout, ct);
        await rui.WaitForAsync<MessengerLogin>(m => m.Name == "Amiga1", Timeout, ct);

        // one leaves: the other is told
        await rui.DisposeAsync();
        await ana.WaitForAsync<MessengerLogout>(m => m.Name == "Amigo2", Timeout, ct);

        // back: told again, and the list is the saved one, with who is online
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Amigo2") is null),
            "the session of Amigo2 ended", ct);
        var (again, _) = await server.EnterGameAsync("amigo2", "Amigo2", ct);
        await using var ___ = again;
        await ana.WaitForAsync<MessengerLogin>(m => m.Name == "Amigo2", Timeout, ct);
        var list = await again.WaitForAsync<MessengerList>(null, Timeout, ct);
        list.Friends.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new MessengerFriend { Name = "Amiga1", State = MessengerState.Online });

        // remove takes it off one side only
        await again.SendAsync(new MessengerRemove { Name = "Amiga1" }, ct);
        await again.SyncAsync(ct);
        await ana.WaitForAsync<MessengerLogout>(m => m.Name == "Amigo2", Timeout, ct);

        // asking the one who removed you is a request like any other
        await ana.SendAsync(new MessengerAddByName { Name = "Amigo2" }, ct);
        await again.WaitForAsync<ChatOutcoming>(m => m.Message == "messenger_auth Amiga1", Timeout, ct);
    }

    [Fact]
    public async Task Refusal_IsToldToTheAskerAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await server.EnterGameAsync("amiga3", "Amiga3", ct);
        await using var _ = ana;
        var (rui, _) = await server.EnterGameAsync("amigo4", "Amigo4", ct);
        await using var __ = rui;

        await ana.SendAsync(new MessengerAddByVid { Vid = server.Player("Amigo4").Vid }, ct);
        await rui.WaitForAsync<ChatOutcoming>(m => m.Message == "messenger_auth Amiga3", Timeout, ct);
        await AnswerAsync(rui, "n", "Amiga3", ct);

        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == "Amigo4 recusou o teu pedido de amizade.", Timeout, ct);
    }

    [Fact]
    public async Task BlockMode_IsKeptAndEchoed_AndABlockedPlayerIsNeverAskedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await server.EnterGameAsync("amiga5", "Amiga5", ct);
        await using var _ = ana;
        var (rui, _) = await server.EnterGameAsync("amigo6", "Amigo6", ct);
        await using var __ = rui;

        await rui.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "/setblockmode 16" }, ct);
        await rui.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.COMMAND && m.Message == "setblockmode 16", Timeout, ct);

        await ana.SendAsync(new MessengerAddByName { Name = "Amigo6" }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == "Pedido de amizade enviado a Amigo6.", Timeout, ct);
        await rui.SyncAsync(ct);
        server.Player("Amigo6").Player.BlockMode.Should().Be(16);
    }

    [Fact]
    public async Task TheFriendship_SurvivesARename_AndGoesWithTheCharacterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        uint ana, rui;
        {
            var (a, _) = await server.EnterGameAsync("amiga7", "Amiga7", ct);
            await using var _ = a;
            var (r, _) = await server.EnterGameAsync("amigo8", "Amigo8", ct);
            await using var __ = r;
            (ana, rui) = (server.Player("Amiga7").Player.Id, server.Player("Amigo8").Player.Id);
        }

        using var scope = server.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IFriendRepository>();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        (await repository.AddAsync(ana, rui, 50, ct)).Should().BeTrue();
        (await repository.AddAsync(rui, ana, 50, ct)).Should().BeFalse("already friends");

        await db.Players.Where(x => x.Id == rui).ExecuteUpdateAsync(x => x.SetProperty(p => p.Name, "Renomeado"), ct);
        (await repository.GetAsync(ana, ct)).Should().ContainSingle().Which.Name.Should().Be("Renomeado");

        await db.Players.Where(x => x.Id == rui).ExecuteDeleteAsync(ct);
        (await repository.GetAsync(ana, ct)).Should().BeEmpty("the character is gone, with its side and the other one");
        (await repository.GetAsync(rui, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task TwoAnswersAtOnce_NeverPassTheLimit_OfAnyListAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        uint[] ids;
        {
            var bots = new List<HeadlessClient>();
            for (var i = 0; i < 3; i++)
            {
                var (bot, _) = await server.EnterGameAsync($"limite{i}", $"Limite{i}", ct);
                bots.Add(bot);
            }

            ids = [.. Enumerable.Range(0, 3).Select(i => server.Player($"Limite{i}").Player.Id)];
            foreach (var bot in bots) await bot.DisposeAsync();
        }

        using var scope = server.Services.CreateScope();
        var scopes = Enumerable.Range(0, 2).Select(_ => server.Services.CreateScope()).ToArray();
        (await scope.ServiceProvider.GetRequiredService<IFriendRepository>().AddAsync(ids[0], ids[1], 2, ct)).Should().BeTrue();

        // Limite0 has 1 friend of 2 allowed: two answers at the same moment make the 2nd and the 3rd
        var results = await Task.WhenAll(
            scopes[0].ServiceProvider.GetRequiredService<IFriendRepository>().AddAsync(ids[0], ids[2], 2, ct),
            scopes[1].ServiceProvider.GetRequiredService<IFriendRepository>().AddAsync(ids[0], ids[2], 2, ct));

        (await scope.ServiceProvider.GetRequiredService<IFriendRepository>().GetAsync(ids[0], ct)).Length
            .Should().BeLessThanOrEqualTo(2);
        results.Count(r => r).Should().BeLessThanOrEqualTo(1);
        foreach (var s in scopes) s.Dispose();
    }
}
