using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Game;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// S1-73: a new guild sends its member list and its ranks (TPacketGCGuild with records), and the bot reads both
/// with the same generated code the server uses.
/// </summary>
public sealed class GuildTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task NewGuild_TheLeaderReadsTheMemberListAndTheRanksAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("guilda", "Guilda", ct);
        await using var _ = bot;
        var player = server.Player("Guilda");

        // like /makeguild, without a GM account
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IGuildManager>()
                .CreateGuildAsync("Testes", player.Player.Id, ct);
        }

        await server.OnTheTickAsync(player.RefreshGuildAsync); // as /makeguild does, from the GM's chat

        var members = await bot.WaitForAsync<GuildMemberPacket>(null, HeadlessClient.DefaultTimeout, ct);
        members.Members.Should().ContainSingle().Which.Name.Should().Be("Guilda");
        var ranks = await bot.WaitForAsync<GuildRankPacket>(null, HeadlessClient.DefaultTimeout, ct);
        ranks.Ranks.Should().HaveCount(GuildConstants.RANKS_LENGTH);
    }

    /// <summary>S2-07: an invite is answered within 10 s, as in the original; a late answer is ignored</summary>
    [Fact]
    public async Task Invite_ExpiresAfterTenSecondsThenANewOneJoinsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leaderBot, _) = await server.EnterGameAsync("convida", "Convida", ct);
        await using var _ = leaderBot;
        var (memberBot, _) = await server.EnterGameAsync("convidado", "Convidado", ct);
        await using var __ = memberBot;
        var leader = server.Player("Convida");
        var member = server.Player("Convidado");
        GuildData guild;
        using (var scope = server.Services.CreateScope())
        {
            guild = await scope.ServiceProvider.GetRequiredService<IGuildManager>()
                .CreateGuildAsync("Convites", leader.Player.Id, ct);
        }

        await server.OnTheTickAsync(() => leader.RefreshGuildAsync());

        await leaderBot.SendAsync(new GuildInviteIncoming { InvitedPlayerId = member.Vid }, ct);
        var invite = await memberBot.WaitForAsync<GuildInviteOutgoing>(null, HeadlessClient.DefaultTimeout, ct);
        invite.GuildId.Should().Be(guild.Id);

        // too late: the invite is gone, the answer is ignored
        await Task.Delay(GuildConstants.INVITE_TIMEOUT + TimeSpan.FromMilliseconds(500), ct);
        await memberBot.SendAsync(new GuildInviteResponse { GuildId = guild.Id, WantsToJoin = true }, ct);
        // handled before the next invite, which goes on another connection: or it would answer that one, in time
        await memberBot.SyncAsync(ct);

        // a new invite, answered in time, puts the player in the guild
        await leaderBot.SendAsync(new GuildInviteIncoming { InvitedPlayerId = member.Vid }, ct);
        await memberBot.WaitForAsync<GuildInviteOutgoing>(p => p.GuildId == guild.Id, HeadlessClient.DefaultTimeout,
            ct);
        member.Player.GuildId.Should().BeNull("the late answer did nothing");
        await memberBot.SendAsync(new GuildInviteResponse { GuildId = guild.Id, WantsToJoin = true }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(member.Player.GuildId == guild.Id),
            "Convidado joined the guild", ct);
    }

    /// <summary>
    /// TPacketCGGuild sub 5: the news a leader posts reaches the handler (length byte, text, terminator, sequence byte)
    /// and comes back to the client as the list of news (TPacketGCGuild sub 9), read by the same generated code.
    /// </summary>
    [Fact]
    public async Task News_TheLeaderPostsOneAndReadsItBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("noticia", "Noticia", ct);
        await using var _ = bot;
        var player = server.Player("Noticia");
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IGuildManager>().CreateGuildAsync("Jornal", player.Player.Id, ct);
        }

        await server.OnTheTickAsync(player.RefreshGuildAsync);

        // a text tag is refused, as on a shop sign: the client would draw it
        await bot.SendAsync(new GuildNewsAddPacket { Message = "|cffff0000aviso" }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Guild.BadNews.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new GuildNewsAddPacket { Message = "Ol\u00e1 a todos" }, ct);
        // the next packet is read in place: a sequence byte lost or doubled would eat or invent it
        await bot.SendAsync(new GuildNewsAddPacket { Message = "Segunda" }, ct);

        var news = await bot.WaitForAsync<GuildNewsPacket>(p => p.News.Length == 2, HeadlessClient.DefaultTimeout, ct);
        news.News.Select(n => n.Message).Should().BeEquivalentTo(["Ol\u00e1 a todos", "Segunda"]);
        news.News.Should().OnlyContain(n => n.PlayerName == "Noticia");
    }
}
