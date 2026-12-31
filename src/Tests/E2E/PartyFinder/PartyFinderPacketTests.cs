using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Finder;
using Pallasite.API.Packets.Party;
using Pallasite.Game;
using Pallasite.Game.PartyFinding;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>PF-02: the packets of the party finder, with bots. A boss of a catalogue of its own (the test map has no spawn file with one)</summary>
public sealed class PartyFinderPacketTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    /// <summary>A boss that takes two (the party is full with the first one accepted)</summary>
    private static readonly FinderTarget Boss = new(0, TargetKind.Boss, "a1", "a1", TestServer.WildDog, "Boss", 40, 0, 0, 1, 2, 600, 900);

    /// <summary>A boss that takes a whole party</summary>
    private static readonly FinderTarget Crowd = new(1, TargetKind.Boss, "a1", "a1", 692, "Crowd", 40, 0, 0, 1, 8, 600, 900);

    private TestServer _server = null!;

    public async ValueTask InitializeAsync()
    {
        _server = new TestServer
        {
            GameSettings = o => o.PartyFinder.Enabled = true,
            ReplaceServices = services => services.Replace(ServiceDescriptor.Singleton(p => PartyFinderHost.Create(p, [Boss, Crowd]))),
        };
        await _server.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _server.DisposeAsync();

    private static uint _request;

    private static uint Next() => ++_request;

    private static async Task<PartyFinderReply> ActAsync(HeadlessClient bot, FinderActKind kind, uint number, ushort target, CancellationToken ct)
    {
        var request = Next();
        await bot.SendAsync(new PartyFinderAct { Request = request, Kind = kind, Number = number, Target = target }, ct);
        return await bot.WaitForAsync<PartyFinderReply>(r => r.Request == request, Timeout, ct);
    }

    private static async Task<PartyFinderParties> PartiesAsync(HeadlessClient bot, CancellationToken ct)
    {
        var request = Next();
        await bot.SendAsync(new PartyFinderGet { Request = request, Kind = FinderGetKind.Parties, Target = 0, Page = 0 }, ct);
        return await bot.WaitForAsync<PartyFinderParties>(r => r.Request == request, Timeout, ct);
    }

    private static async Task<PartyFinderMine> MineAsync(HeadlessClient bot, CancellationToken ct)
    {
        var request = Next();
        await bot.SendAsync(new PartyFinderGet { Request = request, Kind = FinderGetKind.MyParty }, ct);
        return await bot.WaitForAsync<PartyFinderMine>(r => r.Request == request, Timeout, ct);
    }

    private static bool Saw(HeadlessClient bot) =>
        bot.PacketLog.Any(e => !e.Sent && e.Packet is PartyFinderReply or PartyFinderTargets or PartyFinderParties or PartyFinderDrops or PartyFinderMine);

    private async Task<(HeadlessClient Bot, IPlayerEntity Player)> BotAsync(string name, CancellationToken ct)
    {
        var (bot, _) = await _server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        return (bot, _server.Player(name));
    }

    /// <summary>The leader lists; the other asks, is accepted and both are in one party; the first read of the targets and the list</summary>
    [Fact]
    public async Task ListAskAccept_BothInOnePartyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, lead) = await BotAsync("FinderA", ct);
        await using var _ = leader;
        var (guest, one) = await BotAsync("FinderB", ct);
        await using var __ = guest;
        var (bystander, _) = await BotAsync("FinderC", ct); // only plays
        await using var ___ = bystander;

        // opening the window: the targets and "my party"
        var open = Next();
        await guest.SendAsync(new PartyFinderGet { Request = open, Kind = FinderGetKind.Open }, ct);
        var targets = await guest.WaitForAsync<PartyFinderTargets>(t => t.Request == open, Timeout, ct);
        targets.Entries.Should().HaveCount(2);
        targets.Entries[0].Should().BeEquivalentTo(new
        {
            Number = (ushort)0, Kind = (byte)2, Id = "a1", Monster = (uint)TestServer.WildDog, MinPlayers = (byte)1, MaxPlayers = (byte)2, ComesBackMin = 600u, ComesBackMax = 900u, Parties = (byte)0
        });
        (await guest.WaitForAsync<PartyFinderMine>(m => m.Request == open, Timeout, ct)).Listing.Should().Be(0);

        var listed = await ActAsync(leader, FinderActKind.List, 0, 0, ct);
        listed.Ok.Should().Be(1);
        listed.Number.Should().NotBe(0);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyFinder.Listed.Format(Language.Pt, "Boss", "FinderA"), Timeout, ct);

        var parties = await PartiesAsync(guest, ct);
        var entry = parties.Entries.Should().ContainSingle().Subject;
        entry.Number.Should().Be(listed.Number);
        entry.Members[0].Name.Should().Be("FinderA");
        entry.Members[1].Level.Should().Be(0, "no line");

        var ask = await ActAsync(guest, FinderActKind.Ask, listed.Number, 0, ct);
        ask.Ok.Should().Be(1);
        var asks = (await MineAsync(leader, ct)).Entries.Where(e => e.Kind == 2).ToArray();
        asks.Should().ContainSingle().Which.Name.Should().Be("FinderB");

        (await ActAsync(leader, FinderActKind.Accept, asks[0].Number, 0, ct)).Ok.Should().Be(1);
        await guest.WaitForAsync<PartyAdd>(p => p.Pid == lead.Player.Id, Timeout, ct);
        var ended = await guest.WaitForAsync<PartyFinderReply>(r => r.Request == 0, Timeout, ct);
        (ended.Code, ended.Ok).Should().Be(((ushort)0, (byte)1), "the ask ended: he was taken");
        lead.Party.Should().NotBeNull();
        one.Party.Should().BeSameAs(lead.Party);

        // the party of 2 is full: out of the list; the leader reads who is in it, in his own party everybody has a name
        (await PartiesAsync(guest, ct)).Entries.Should().BeEmpty();
        (await MineAsync(guest, ct)).Entries.Select(e => e.Name).Should().Equal("FinderA", "FinderB");

        // a bot that never sent a packet of the finder was sent none
        Saw(bystander).Should().BeFalse();
    }

    /// <summary>The leader is told of a request that comes and of one that is taken back, and the asker of the answer, without asking for them</summary>
    [Fact]
    public async Task TheLeaderAndTheAsker_AreToldWhatChangedWithoutAskingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, lead) = await BotAsync("FinderP", ct);
        await using var _ = leader;
        var (guest, one) = await BotAsync("FinderQ", ct);
        await using var __ = guest;
        var listed = await ActAsync(leader, FinderActKind.List, 0, 0, ct);

        // a request comes: the leader reads it at once
        await ActAsync(guest, FinderActKind.Ask, listed.Number, 0, ct);
        var came = await leader.WaitForAsync<PartyFinderMine>(m => m.Request == 0 && m.Entries.Any(e => e.Kind == 2), Timeout, ct);
        came.Entries.Single(e => e.Kind == 2).Name.Should().Be("FinderQ");
        came.Listing.Should().Be(listed.Number);
        (await guest.WaitForAsync<PartyFinderMine>(m => m.Request == 0 && m.OwnAsk == listed.Number, Timeout, ct)).Should().NotBeNull("the asker reads his own ask");

        // taken back: the leader reads that it is gone
        await ActAsync(guest, FinderActKind.Withdraw, 0, 0, ct);
        await leader.WaitForAsync<PartyFinderMine>(m => m.Request == 0 && m.Listing == listed.Number && m.Entries.All(e => e.Kind != 2), Timeout, ct);

        // asked again and accepted: the asker has his party and no open ask, told without asking
        await Task.Delay(PartyFinder.PushEvery + TimeSpan.FromMilliseconds(100), ct);
        await ActAsync(guest, FinderActKind.Ask, listed.Number, 0, ct);
        var number = (await leader.WaitForAsync<PartyFinderMine>(m => m.Request == 0 && m.Entries.Any(e => e.Kind == 2), Timeout, ct)).Entries.Single(e => e.Kind == 2).Number;
        (await ActAsync(leader, FinderActKind.Accept, number, 0, ct)).Ok.Should().Be(1);
        var joined = await guest.WaitForAsync<PartyFinderMine>(m => m.Request == 0 && m.OwnAsk == 0 && m.Entries.Any(e => e.Name == "FinderP"), Timeout, ct);
        joined.Entries.Select(e => e.Name).Should().Contain("FinderQ");
        one.Party.Should().BeSameAs(lead.Party);
    }

    [Fact]
    public async Task ARefusedAsker_IsToldHisAskIsGoneWithoutAskingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await BotAsync("FinderR", ct);
        await using var _ = leader;
        var (guest, _) = await BotAsync("FinderS", ct);
        await using var __ = guest;
        var listed = await ActAsync(leader, FinderActKind.List, 0, 0, ct);
        await ActAsync(guest, FinderActKind.Ask, listed.Number, 0, ct);
        var number = (await leader.WaitForAsync<PartyFinderMine>(m => m.Request == 0 && m.Entries.Any(e => e.Kind == 2), Timeout, ct)).Entries.Single(e => e.Kind == 2).Number;
        await guest.WaitForAsync<PartyFinderMine>(m => m.Request == 0 && m.OwnAsk == listed.Number, Timeout, ct);

        await ActAsync(leader, FinderActKind.Refuse, number, 0, ct);

        await guest.WaitForAsync<PartyFinderMine>(m => m.Request == 0 && m.OwnAsk == 0, Timeout, ct);
        await leader.WaitForAsync<PartyFinderMine>(m => m.Request == 0 && m.Entries.All(e => e.Kind != 2), Timeout, ct);
    }

    [Fact]
    public async Task AskRefused_TheAskerIsToldAndStaysAloneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, lead) = await BotAsync("FinderD", ct);
        await using var _ = leader;
        var (guest, one) = await BotAsync("FinderE", ct);
        await using var __ = guest;

        var listed = await ActAsync(leader, FinderActKind.List, 0, 0, ct);
        await ActAsync(guest, FinderActKind.Ask, listed.Number, 0, ct);
        var number = (await MineAsync(leader, ct)).Entries.Single(e => e.Kind == 2).Number;

        (await ActAsync(leader, FinderActKind.Refuse, number, 0, ct)).Ok.Should().Be(1);

        var ended = await guest.WaitForAsync<PartyFinderReply>(r => r.Request == 0, Timeout, ct);
        ended.Code.Should().Be((ushort)FinderCode.Refused);
        one.Party.Should().BeNull();
        // the same account asks the same leader again: the 5 minutes of the pair
        (await ActAsync(guest, FinderActKind.Ask, listed.Number, 0, ct)).Code.Should().Be((ushort)FinderCode.PairWait);
    }

    [Fact]
    public async Task FullParty_TheOtherAskEndsAsFullAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await BotAsync("FinderF", ct);
        await using var _ = leader;
        var (first, _) = await BotAsync("FinderG", ct);
        await using var __ = first;
        var (second, two) = await BotAsync("FinderH", ct);
        await using var ___ = second;

        var listed = await ActAsync(leader, FinderActKind.List, 0, 0, ct);
        await ActAsync(first, FinderActKind.Ask, listed.Number, 0, ct);
        await ActAsync(second, FinderActKind.Ask, listed.Number, 0, ct);
        var asks = (await MineAsync(leader, ct)).Entries.Where(e => e.Kind == 2).ToArray();
        asks.Should().HaveCount(2);

        await ActAsync(leader, FinderActKind.Accept, asks.Single(a => a.Name == "FinderG").Number, 0, ct);

        var ended = await second.WaitForAsync<PartyFinderReply>(r => r.Request == 0, Timeout, ct);
        ended.Code.Should().Be((ushort)FinderCode.Full);
        two.Party.Should().BeNull();
    }

    [Fact]
    public async Task AnotherKingdomSeesNothing_AndAnInventedNumberIsNotFoundAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await BotAsync("FinderI", ct);
        await using var _ = leader;
        var (foreigner, other) = await BotAsync("FinderJ", ct);
        await using var __ = foreigner;
        await _server.OnTheTickAsync(() => other.Player.Empire = other.Player.Empire == EEmpire.JINNO ? EEmpire.CHUNJO : EEmpire.JINNO);

        var listed = await ActAsync(leader, FinderActKind.List, 0, 0, ct);

        (await PartiesAsync(foreigner, ct)).Entries.Should().BeEmpty();
        var reply = await ActAsync(foreigner, FinderActKind.Ask, listed.Number, 0, ct);
        var invented = await ActAsync(foreigner, FinderActKind.Ask, listed.Number ^ 0x5A5A5A5Au, 0, ct);
        (reply.Ok, reply.Code).Should().Be(((byte)0, (ushort)FinderCode.NotFound), "the same answer as for a number that does not exist");
        invented.Code.Should().Be(reply.Code);
    }

    [Fact]
    public async Task ABotInTheListedParty_ReadsTheLineOfChat_AndNoPacketOfTheFinderAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, lead) = await BotAsync("FinderK", ct);
        await using var _ = leader;
        var (member, mine) = await BotAsync("FinderL", ct);
        await using var __ = member;
        // the party of the original: an invitation
        await leader.SendAsync(new PartyInviteRequest { Vid = mine.Vid }, ct);
        await member.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await member.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await member.WaitForAsync<PartyAdd>(p => p.Pid == lead.Player.Id, Timeout, ct);

        (await ActAsync(leader, FinderActKind.List, 0, 1, ct)).Ok.Should().Be(1);

        await member.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyFinder.Listed.Format(Language.Pt, "Crowd", "FinderK"), Timeout, ct);
        await member.SyncAsync(ct);
        Saw(member).Should().BeFalse();
    }

    [Fact]
    public async Task InvalidPackets_AreRefusedWithACode_AndNothingChangesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await BotAsync("FinderM", ct);
        await using var _ = bot;

        (await ActAsync(bot, (FinderActKind)99, 0, 0, ct)).Code.Should().Be((ushort)FinderCode.BadRequest);
        (await ActAsync(bot, FinderActKind.List, 0, 7, ct)).Code.Should().Be((ushort)FinderCode.NoTarget);
        var request = Next();
        await bot.SendAsync(new PartyFinderGet { Request = request, Kind = FinderGetKind.Parties, Target = 0, Page = 200 }, ct); // no list could have such a page
        (await bot.WaitForAsync<PartyFinderReply>(r => r.Request == request, Timeout, ct)).Code.Should().Be((ushort)FinderCode.BadRequest);
        request = Next();
        await bot.SendAsync(new PartyFinderGet { Request = request, Kind = FinderGetKind.Parties, Target = 0, Page = 5 }, ct); // a list that got shorter
        (await bot.WaitForAsync<PartyFinderReply>(r => r.Request == request, Timeout, ct)).Code.Should().Be((ushort)FinderCode.Gone);
        (await MineAsync(bot, ct)).Listing.Should().Be(0);
    }

    /// <summary>Invalid packets count on the abuse counter of the connection (50 of them close it, as 50 dropped packets do); neighbours are not touched</summary>
    [Fact]
    public async Task ABurstOfInvalidPackets_ClosesTheConnection_AndTheNeighbourIsNotTouchedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (neighbour, _) = await BotAsync("FinderN", ct);
        await using var _ = neighbour;
        var (flooder, _) = await BotAsync("FinderO", ct);
        await using var __ = flooder;

        try
        {
            for (var i = 0; i < 120; i++)
                await flooder.SendAsync(new PartyFinderAct { Request = Next(), Kind = (FinderActKind)99 }, ct);
        }
        catch (IOException)
        {
            // closed while still sending
        }

        await TestServer.WaitUntilAsync(
            () => Task.FromResult(_server.Logs.Any(l => l.Contains("Closing the connection of FinderO: packets over the limit too often"))),
            "the server closed the connection of FinderO", ct);
        var wait = () => flooder.WaitForAsync<ChatOutcoming>(_ => false, Timeout, ct);
        await wait.Should().ThrowAsync<IOException>();
        await neighbour.SyncAsync(ct);
        _server.Logs.Should().NotContain(l => l.Contains("Closing the connection of FinderN"));
    }

    /// <summary>A click on a listing that ended less than a minute ago answers "gone" and counts for nothing: it never ends the connection</summary>
    [Fact]
    public async Task HonestLateClicks_AreAnsweredGone_AndNeverCloseTheConnectionAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await BotAsync("FinderP", ct);
        await using var _ = leader;
        var (guest, _) = await BotAsync("FinderQ", ct);
        await using var __ = guest;
        var listed = await ActAsync(leader, FinderActKind.List, 0, 0, ct);
        (await ActAsync(leader, FinderActKind.Stop, 0, 0, ct)).Ok.Should().Be(1);

        for (var i = 0; i < 120; i++)
            await guest.SendAsync(new PartyFinderAct { Request = Next(), Kind = FinderActKind.Ask, Number = listed.Number }, ct);

        var last = await ActAsync(guest, FinderActKind.Ask, listed.Number, 0, ct);
        last.Code.Should().Be((ushort)FinderCode.Gone);
        await guest.SyncAsync(ct);
        _server.Logs.Should().NotContain(l => l.Contains("Closing the connection of FinderQ"));
    }

    /// <summary>A packet before the game is ignored; a dead player and one with a window of the market open are refused with one code and nothing is listed</summary>
    [Fact]
    public async Task EveryState_ThatRefuses_ListsNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var finder = _server.Services.GetRequiredService<PartyFinder>();

        // the loading of the character: the dispatcher drops it, the connection stays
        await _server.CreateAccountAsync("finderloading");
        await using (var loading = await HeadlessClient.ConnectAsync(_server.Auth, _server.Game, "finderloading", TestServer.Password, cancellationToken: ct))
        {
            await loading.CreateOrSelectCharacterAsync("FinderLoading", Pallasite.API.Game.Types.Players.EPlayerClassGendered.SURA_MALE, ct);
            await loading.SendAsync(new PartyFinderAct { Request = Next(), Kind = FinderActKind.List, Target = 0 }, ct);
            await loading.SendAsync(new PartyFinderGet { Request = Next(), Kind = FinderGetKind.Open }, ct);
            await loading.EnterGameAsync(ct);
            await loading.WaitForAsync<Pallasite.API.Packets.Skills.SkillLevels>(null, Timeout, ct);
            await loading.SyncAsync(ct);
            Saw(loading).Should().BeFalse();
        }

        finder.Listings.Should().Be(0);

        var (dead, deadPlayer) = await BotAsync("FinderDead", ct);
        await using var _ = dead;
        await _server.OnTheTickAsync(() => ((Pallasite.Game.World.Entities.PlayerEntity)deadPlayer).Die());
        (await ActAsync(dead, FinderActKind.List, 0, 0, ct)).Code.Should().Be((ushort)FinderCode.Busy);

        var (busy, busyPlayer) = await BotAsync("FinderBusy", ct);
        await using var __ = busy;
        await _server.OnTheTickAsync(() => ((Pallasite.Game.World.Entities.PlayerEntity)busyPlayer).MarketBusy = true);
        (await ActAsync(busy, FinderActKind.List, 0, 0, ct)).Code.Should().Be((ushort)FinderCode.Busy);

        finder.Listings.Should().Be(0);
    }

    /// <summary>The box "block requests to join a party" of the options window (<c>/setblockmode</c>): no listing while it is on, and a listing ends when it is turned on</summary>
    [Fact]
    public async Task TheBlockBoxOfTheOptionsWindow_StopsListingsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await BotAsync("FinderBlock", ct);
        await using var _ = bot;
        async Task BoxAsync(int mask)
        {
            await bot.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "/setblockmode " + mask }, ct);
            await bot.SyncAsync(ct);
        }

        await BoxAsync(32); // PartyRequest
        (await ActAsync(bot, FinderActKind.List, 0, 0, ct)).Code.Should().Be((ushort)FinderCode.Blocks);
        await BoxAsync(0);
        (await ActAsync(bot, FinderActKind.List, 0, 0, ct)).Ok.Should().Be(1);
        await BoxAsync(32);
        await TestServer.WaitUntilAsync(async () => (await MineAsync(bot, ct)).Listing == 0, "the listing ended when the box was turned on", ct);
    }

    /// <summary>The drops tab: each bot reads the chance of its own level, in one packet for the part</summary>
    [Fact]
    public async Task TheDrops_AreTheChanceOfTheLevelOfWhoAsksAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (low, _) = await BotAsync("FinderR", ct);
        await using var _ = low;
        var (high, tall) = await BotAsync("FinderS", ct);
        await using var __ = high;
        await _server.OnTheTickAsync(() => tall.Player.Level = 30);

        async Task<PartyFinderDrops> DropsAsync(HeadlessClient bot)
        {
            var request = Next();
            await bot.SendAsync(new PartyFinderGet { Request = request, Kind = FinderGetKind.Drops, Target = 0 }, ct);
            return await bot.WaitForAsync<PartyFinderDrops>(d => d.Request == request, Timeout, ct);
        }

        var first = await DropsAsync(low);
        var second = await DropsAsync(high);

        (first.Level, second.Level).Should().Be(((byte)1, (byte)30));
        (first.Part, first.Parts).Should().Be(((byte)0, (byte)1));
        var mine = first.Rows.Should().ContainSingle(r => r.Item == 99999).Subject;
        var his = second.Rows.Should().ContainSingle(r => r.Item == 99999).Subject;
        (mine.Monster, mine.Count).Should().Be(((uint)TestServer.WildDog, 3u));
        mine.Chance.Should().BeGreaterThan(0u);
        his.Chance.Should().NotBe(mine.Chance, "each has the chance of his own level");
    }

    [Fact]
    public async Task SwitchedOff_AnswersClosed_AndStaysConnectedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var off = new TestServer { ReplaceServices = services => services.Replace(ServiceDescriptor.Singleton(p => PartyFinderHost.Create(p, [Boss, Crowd]))) };
        await off.InitializeAsync();
        var (bot, _) = await off.EnterGameAsync("fechado", "Fechado", ct);
        await using var _ = bot;

        var reply = await ActAsync(bot, FinderActKind.List, 0, 0, ct);

        reply.Code.Should().Be((ushort)FinderCode.Closed);
        await bot.SyncAsync(ct);
    }
}
