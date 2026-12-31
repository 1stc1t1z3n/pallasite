using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Packets.Party;

namespace E2E;

/// <summary>The party and guild lines: who reads them, who does not, and the other processes</summary>
public sealed class PartyGuildChatTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static Task SayAsync(HeadlessClient bot, ChatMessageType type, string text, CancellationToken ct) =>
        bot.SendAsync(new ChatIncoming { MessageType = type, Message = text }, ct);

    private static Task<ChatOutcoming> ReadsAsync(HeadlessClient bot, ChatMessageType type, string line, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.MessageType == type && m.Message == line, Timeout, ct);

    private static int Lines(HeadlessClient bot, ChatMessageType type) =>
        bot.PacketLog.Count(e => e.Packet is ChatOutcoming m && m.MessageType == type);

    [Fact]
    public async Task PartyLine_ReachesTheMembersOnly_AndNotWhoHasLeftOrIsMutedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        await using var leader = (await server.EnterGameAsync("conversa1", "Conversa1", ct)).Item1;
        await using var second = (await server.EnterGameAsync("conversa2", "Conversa2", ct)).Item1;
        await using var third = (await server.EnterGameAsync("conversa3", "Conversa3", ct)).Item1;
        await using var outsider = (await server.EnterGameAsync("conversa4", "Conversa4", ct)).Item1;

        await SayAsync(leader, ChatMessageType.GROUP, "ninguém", ct);
        await ReadsAsync(leader, ChatMessageType.INFO, Texts.Party.NotInParty.Format(Language.Pt), ct);

        foreach (var (guest, name) in new[] { (second, "Conversa2"), (third, "Conversa3") })
        {
            await leader.SendAsync(new PartyInviteRequest { Vid = server.Player(name).Vid }, ct);
            var invite = await guest.WaitForAsync<PartyInvite>(_ => true, Timeout, ct);
            await guest.SendAsync(new PartyInviteAnswer { LeaderVid = invite.LeaderVid, Accept = 1 }, ct);
            await server.WaitOnTheTickAsync(() => ((PlayerEntity)server.Player(name)).Party is not null, "joined", ct);
        }

        // the dead may talk
        await server.OnTheTickAsync(() => server.Player("Conversa2").Die());
        await SayAsync(second, ChatMessageType.GROUP, "vamos\tjá", ct);
        var speaker = server.Player("Conversa2");
        foreach (var member in new[] { leader, second, third })
        {
            var line = await ReadsAsync(member, ChatMessageType.GROUP, "Conversa2 : vamos já", ct);
            (line.Vid, line.Empire).Should().Be((speaker.Vid, speaker.Empire));
        }

        await third.SendAsync(new PartyLeave { Pid = server.Player("Conversa3").Player.Id }, ct);
        await server.WaitOnTheTickAsync(() => ((PlayerEntity)server.Player("Conversa3")).Party is null, "left", ct);
        await SayAsync(third, ChatMessageType.GROUP, "ainda?", ct);
        await ReadsAsync(third, ChatMessageType.INFO, Texts.Party.NotInParty.Format(Language.Pt), ct);
        await SayAsync(leader, ChatMessageType.GROUP, "só nós", ct);
        await ReadsAsync(second, ChatMessageType.GROUP, "Conversa1 : só nós", ct);

        // a mute on the account holds here as for the shout
        var muted = (PlayerEntity)server.Player("Conversa2");
        await using (var scope = server.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISanctionService>()
                .ApplyAsync(muted.Player.AccountId, SanctionKind.MUTE, "x", "Marta", null, Guid.NewGuid(), ct);
        }

        muted.Mute.Invalidate();
        var infos = Lines(second, ChatMessageType.INFO);
        await SayAsync(second, ChatMessageType.GROUP, "calado", ct);
        // the muted one is told: no sync line of his would come back
        await server.WaitOnTheTickAsync(() => Lines(second, ChatMessageType.INFO) > infos, "told of the mute", ct);
        await leader.SyncAsync(ct);
        await third.SyncAsync(ct);
        await outsider.SyncAsync(ct);
        Lines(leader, ChatMessageType.GROUP).Should().Be(2);
        Lines(second, ChatMessageType.GROUP).Should().Be(2);
        Lines(third, ChatMessageType.GROUP).Should().Be(1, "he had left before the second line");
        Lines(outsider, ChatMessageType.GROUP).Should().Be(0);
    }

    [Fact]
    public async Task GuildLine_ReachesTheMembersOnBothProcesses_AndNobodyElseAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var one = new TestServer();
        await using var two = new TestServer();
        await one.InitializeAsync();
        await two.InitializeAsync();
        await using var ana = (await one.EnterGameAsync("guildfala1", "Fala1", ct)).Item1;
        await using var rui = (await one.EnterGameAsync("guildfala2", "Fala2", ct)).Item1;
        await using var outsider = (await one.EnterGameAsync("guildfala3", "Fala3", ct)).Item1;
        await using var far = (await two.EnterGameAsync("guildfala4", "Fala4", ct)).Item1;
        await using var farOutsider = (await two.EnterGameAsync("guildfala5", "Fala5", ct)).Item1;

        await SayAsync(ana, ChatMessageType.GUILD, "ninguém", ct);
        await ReadsAsync(ana, ChatMessageType.INFO, Texts.Guild.NotInGuild.Format(Language.Pt), ct);

        // the guild ids are the same on both, as with one database
        var guild = await FoundAsync(one, "Fala1", "Fala2");
        (await FoundAsync(two, "Fala4")).Should().Be(guild);

        // the shared cache of the two
        var relay = one.Services.GetRequiredService<ICacheManager>().Shared.Subscribe();
        var told = 0;
        relay.Register<GuildChatMessage>(GuildChatMessage.Channel, m =>
        {
            Interlocked.Increment(ref told);
            _ = two.Services.GetRequiredService<ICacheManager>().Shared.PublishAsync(GuildChatMessage.Channel, m).AsTask();
        });
        relay.Listen();

        await SayAsync(ana, ChatMessageType.GUILD, "olá a todos", ct);
        foreach (var (member, server, name) in new[] { (ana, one, "Fala1"), (rui, one, "Fala2"), (far, two, "Fala4") })
        {
            var line = await ReadsAsync(member, ChatMessageType.GUILD, "Fala1 : olá a todos", ct);
            (line.Vid, line.Empire).Should().Be((0u, server.Player(name).Empire), "no vid, and the reader's kingdom");
        }

        // from the other process: cleaned again, and a line over the limit is dropped
        var other = two.Services.GetRequiredService<ICacheManager>().Shared;
        GuildChatMessage From(string text) => new() { OwnerCore = Guid.NewGuid(), GuildId = guild, Message = text };
        await other.PublishAsync(GuildChatMessage.Channel, From(new string('a', ChatManager.MaxLineLength + 1)));
        await other.PublishAsync(GuildChatMessage.Channel, From("Longe : fim\n\u0001"));
        await ReadsAsync(far, ChatMessageType.GUILD, "Longe : fim ", ct);

        await ana.SyncAsync(ct);
        await rui.SyncAsync(ct);
        await outsider.SyncAsync(ct);
        await farOutsider.SyncAsync(ct);
        Lines(ana, ChatMessageType.GUILD).Should().Be(1, "her own line comes once");
        Lines(rui, ChatMessageType.GUILD).Should().Be(1);
        Lines(far, ChatMessageType.GUILD).Should().Be(2);
        Lines(outsider, ChatMessageType.GUILD).Should().Be(0);
        Lines(farOutsider, ChatMessageType.GUILD).Should().Be(0);
        told.Should().Be(1);
    }

    /// <summary>A whisper to nobody is answered in its turn: the lines before it were handled, also when the sync line would be refused</summary>
    private static async Task HandledAsync(HeadlessClient bot, CancellationToken ct)
    {
        var name = "N" + Guid.NewGuid().ToString("N")[..10];
        await bot.SendAsync(new WhisperIncoming { NameTo = name, Message = "?" }, ct);
        await bot.WaitForAsync<WhisperOutcoming>(w => w.NameFrom == name, Timeout, ct);
    }

    private static async Task JoinPartyAsync(TestServer server, HeadlessClient leader, HeadlessClient guest, string name, CancellationToken ct)
    {
        await leader.SendAsync(new PartyInviteRequest { Vid = server.Player(name).Vid }, ct);
        var invite = await guest.WaitForAsync<PartyInvite>(_ => true, Timeout, ct);
        await guest.SendAsync(new PartyInviteAnswer { LeaderVid = invite.LeaderVid, Accept = 1 }, ct);
        await server.WaitOnTheTickAsync(() => ((PlayerEntity)server.Player(name)).Party is not null, "joined", ct);
    }

    [Fact]
    public async Task WhoWatches_SpeaksNeitherToThePartyNorToTheGuildAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        await using var staff = (await server.EnterGameAsync("vigia1", "Vigia1", ct)).Item1;
        await using var member = (await server.EnterGameAsync("vigia2", "Vigia2", ct)).Item1;
        await FoundAsync(server, "Vigia1", "Vigia2");
        var player = (PlayerEntity)server.Player("Vigia1");
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.PermissionUsers.Add(new PermUser { GroupId = PermGroup.OperatorGroup, PlayerId = player.Player.Id });
            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(() => player.Groups.Add(PermGroup.OperatorGroup));
        await staff.ChatAsync("/invisible", ct);
        await server.WaitOnTheTickAsync(() => player.Invisible, "watching", ct);

        var refusal = Texts.Gm.Watching.Format(Language.Pt);
        foreach (var type in new[] { ChatMessageType.GROUP, ChatMessageType.GUILD })
        {
            var told = staff.PacketLog.Count(e => e.Packet is ChatOutcoming m && m.Message == refusal);
            await SayAsync(staff, type, "aqui", ct);
            await HandledAsync(staff, ct);
            staff.PacketLog.Count(e => e.Packet is ChatOutcoming m && m.Message == refusal).Should().Be(told + 1, $"{type}");
        }

        await member.SyncAsync(ct);
        Lines(member, ChatMessageType.GUILD).Should().Be(0);
        Lines(staff, ChatMessageType.GUILD).Should().Be(0);
    }

    [Fact]
    public async Task PartyAndGuildLines_PassTheFloodCounterTheChatBlockAndThePriceOfATagAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const string link = "|cfff1e6c0|Hitem:10:0:0:0:0|h[Espada]|h|r";
        await using var server = new TestServer
        {
            GameSettings = o => (o.Chat.FloodLinesPerWindow, o.Chat.WindowSeconds, o.Chat.FloodAction) = (10, 600, ChatFloodAction.Drop),
        };
        await server.InitializeAsync();
        await using var inParty = (await server.EnterGameAsync("portao1", "Portao1", ct)).Item1;
        await using var inGuild = (await server.EnterGameAsync("portao2", "Portao2", ct)).Item1;
        await using var reader = (await server.EnterGameAsync("portao3", "Portao3", ct)).Item1;
        await JoinPartyAsync(server, inParty, reader, "Portao3", ct);
        await FoundAsync(server, "Portao2", "Portao3");

        foreach (var (bot, name, type) in new[] { (inParty, "Portao1", ChatMessageType.GROUP), (inGuild, "Portao2", ChatMessageType.GUILD) })
        {
            var player = (PlayerEntity)server.Player(name);
            await server.OnTheTickAsync(() => player.AddAffect(PlayerEntity.ChatBlockAffect, EApplyType.NONE, 0, 0, 600, 0, evenIfZero: true));
            await SayAsync(bot, type, "bloqueado", ct); // line 1 of the window
            // told the time left (a whisper would be refused too, so the text is what to wait for)
            await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Chat.BlockedMinutesSeconds.Format(Language.Pt, 10, 0) ||
                                                       m.Message == Texts.Chat.BlockedMinutesSeconds.Format(Language.Pt, 9, 59), Timeout, ct);
            await server.OnTheTickAsync(() => player.RemoveAffects(PlayerEntity.ChatBlockAffect));

            await SayAsync(bot, type, link, ct); // line 2: no Glass of Insight
            await ReadsAsync(bot, ChatMessageType.INFO, Texts.Chat.Needed.Format(Language.Pt, "Vidro da Perspicácia"), ct);
            var prisms = await server.GiveItemAsync(player, TestServer.Prism, i => i.Count = 3);
            await SayAsync(bot, type, link, ct); // line 3: one is used up
            await ReadsAsync(reader, type, name + " : " + link, ct);
            (await server.ReadAsync(() => (int)prisms.Count)).Should().Be(2);

            for (var i = 4; i <= 14; i++) await SayAsync(bot, type, $"linha {i}", ct);
            await HandledAsync(bot, ct);
            await reader.SyncAsync(ct);
            // nine lines of the window pass the counter: the tagged one and six of the plain ones reach the reader
            Lines(reader, type).Should().Be(7, $"{type}");
        }
    }

    private static async Task<uint> FoundAsync(TestServer server, string leader, params string[] members)
    {
        uint id;
        using (var scope = server.Services.CreateScope())
        {
            var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
            id = (await guilds.CreateGuildAsync("Conversa", server.Player(leader).Player.Id)).Id;
            foreach (var member in members) await guilds.AddMemberAsync(id, server.Player(member).Player.Id, 2);
        }

        foreach (var who in members.Prepend(leader))
        {
            var player = server.Player(who);
            await server.OnTheTickAsync(async () => await player.RefreshGuildAsync());
        }

        return id;
    }
}
