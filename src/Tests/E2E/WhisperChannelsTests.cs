using System.Globalization;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Caching;
using Pallasite.Caching.InMemory;
using Pallasite.Game;
using Pallasite.Game.Friends;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Whispers between two channels of one realm, two servers on one shared cache (docs/design/whispers.md)</summary>
public sealed class WhisperChannelsTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const string Link = "|cfff1e6c0|Hitem:10:0:0:0:0|h[Espada]|h|r";
    private const string Words = "vamos caçar lobos amanhã";

    private readonly InMemoryRedisStore _realm = new();
    private readonly List<HeadlessClient> _bots = [];
    private TestServer _one = null!, _two = null!;
    private volatile bool _down;

    private TestServer Server(int channel, int limit = 200) => new()
    {
        GameSettings = o => o.Chat.RemoteLinesPerSecond = limit,
        Configuration = new Dictionary<string, string?>
        {
            ["Hosting:ChannelId"] = channel.ToString(CultureInfo.InvariantCulture),
            ["Game:Channels:0:Id"] = "1", ["Game:Channels:0:Name"] = "CH1",
            ["Game:Channels:1:Id"] = "2", ["Game:Channels:1:Name"] = "CH2",
        },
        ReplaceServices = services =>
        {
            services.RemoveAllKeyed<IRedisStore>(CacheStoreType.SHARED);
            services.AddKeyedSingleton<IRedisStore>(CacheStoreType.SHARED, _realm);
            if (channel == 1)
                CloseSaveTests.Decorate<IRedisStore>(services, _ => _down ? throw new IOException("the cache is down") : Task.CompletedTask);
        },
    };

    public async ValueTask InitializeAsync()
    {
        _one = Server(1);
        _two = Server(2);
        await _one.InitializeAsync();
        await _two.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _down = false;
        foreach (var bot in _bots) await bot.DisposeAsync();
        await _one.DisposeAsync();
        await _two.DisposeAsync();
    }

    private async Task<(HeadlessClient Bot, PlayerEntity Player)> EnterAsync(TestServer server, string name)
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("u" + name, name, ct);
        _bots.Add(bot);
        await TestServer.WaitUntilAsync(async () => await _realm.ExistsAsync(FriendsManager.KeyOf(name)) == 1, name + " is shown online", ct);
        return (bot, (PlayerEntity)server.Player(name));
    }

    /// <summary>The database of the realm is one; here each server has its own, so the other one gets the character and his group too</summary>
    private static async Task GroupInTheDatabaseAsync(TestServer server, string name, Guid group)
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, character) = await server.EnterGameAsync("d" + name, name, ct);
        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer(name) is null), name + " left", ct);
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        db.PermissionUsers.Add(new PermUser { GroupId = group, PlayerId = character.Id });
        await db.SaveChangesAsync(ct);
    }

    private static Task WhisperAsync(HeadlessClient bot, string to, string text) =>
        bot.SendAsync(new WhisperIncoming { NameTo = to, Message = text }, TestContext.Current.CancellationToken);

    private static Task<WhisperOutcoming> NextAsync(HeadlessClient bot) =>
        bot.WaitForAsync<WhisperOutcoming>(null, Timeout, TestContext.Current.CancellationToken);

    private static WhisperOutcoming[] All(HeadlessClient bot) => [.. bot.PacketLog.Where(e => !e.Sent).Select(e => e.Packet).OfType<WhisperOutcoming>()];

    private static void Is(WhisperOutcoming whisper, WhisperType type, string name, string text) =>
        (whisper.Type, whisper.NameFrom, whisper.Message).Should().Be((type, name, text));

    [Fact]
    public async Task AWhisper_ReachesTheOtherChannel_OnceAndInOrder_AsFarAsTheKingdomIsReadAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync(_one, "Ana");
        var (b, pb) = await EnterAsync(_two, "Rui");
        await _one.OnTheTickAsync(() => pa.Empire = EEmpire.SHINSOO);
        await _two.OnTheTickAsync(() => pb.Empire = EEmpire.SHINSOO);

        for (var i = 0; i < 4; i++) await WhisperAsync(a, "rUI", "linha " + i);
        for (var i = 0; i < 4; i++) Is(await NextAsync(b), WhisperType.CHAT, "Ana", "linha " + i);
        await WhisperAsync(b, "Ana", "olá");
        Is(await NextAsync(a), WhisperType.CHAT, "Rui", "olá");

        // another kingdom reads it as on one process
        await _two.OnTheTickAsync(() => pb.Empire = EEmpire.CHUNJO);
        await WhisperAsync(a, "Rui", Words);
        Is(await NextAsync(b), WhisperType.CHAT, "Ana", KingdomLanguage.Scramble(Words, 0, EEmpire.SHINSOO, 10));
        await _two.OnTheTickAsync(() => pb.OverrideSpecialGains(new SpecialGains { LanguageRing = true }));
        await WhisperAsync(a, "Rui", Words);
        Is(await NextAsync(b), WhisperType.CHAT, "Ana", Words);
        await _two.OnTheTickAsync(() => pb.OverrideSpecialGains(default));
        await _one.OnTheTickAsync(() => pa.OverrideSpecialGains(new SpecialGains { LanguageRing = true }));
        await WhisperAsync(a, "Rui", Words);
        Is(await NextAsync(b), WhisperType.CHAT, "Ana", Words);

        await WhisperAsync(a, "Ninguem", "olá");
        Is(await NextAsync(a), WhisperType.UNKNOWN_RECIPIENT, "Ninguem", "");
        await a.SyncAsync(ct);
        await b.SyncAsync(ct);
        All(a).Should().HaveCount(2, "a whisper that arrives has no answer");
        All(b).Should().HaveCount(7, "each arrived once");
    }

    [Fact]
    public async Task HisBoxRefuses_AndOnlyWhoIsStaffInTheDatabaseGetsThroughAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await GroupInTheDatabaseAsync(_two, "Mestre", PermGroup.OperatorGroup);
        var (staff, ps) = await EnterAsync(_one, "Mestre");
        var (a, pa) = await EnterAsync(_one, "Ana");
        var (b, _) = await EnterAsync(_two, "Rui");
        await b.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "/setblockmode 8" }, ct);
        await b.WaitForAsync<ChatOutcoming>(m => m.Message == "setblockmode 8", Timeout, ct);
        var refused = Texts.Chat.WhisperBlocked.Format(Language.Pt, "Rui");

        await WhisperAsync(a, "rui", "olá");
        Is(await NextAsync(a), WhisperType.ERROR, "Rui", refused);

        // a group that only the sender's process has in memory gives nothing on the other
        await _one.OnTheTickAsync(() => pa.Groups.Add(PermGroup.OperatorGroup));
        await WhisperAsync(a, "Rui", "olá");
        Is(await NextAsync(a), WhisperType.ERROR, "Rui", refused);

        await _one.OnTheTickAsync(() => ps.Groups.Add(PermGroup.OperatorGroup));
        await WhisperAsync(staff, "Rui", "bom dia");
        Is(await NextAsync(b), WhisperType.STAFF, "Mestre", "bom dia");
        await b.SyncAsync(ct);
        All(b).Should().ContainSingle();
        All(staff).Should().BeEmpty();
    }

    [Fact]
    public async Task WhoWatchesOnTheOtherChannel_ReadsIt_AndIsNobodyToWhoIsBelowHisRankAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await GroupInTheDatabaseAsync(_two, "Mestre", PermGroup.OperatorGroup);
        var (staff, ps) = await EnterAsync(_one, "Mestre");
        var (helper, ph) = await EnterAsync(_one, "Ajuda");
        var (a, _) = await EnterAsync(_one, "Ana");
        var (hidden, pw) = await EnterAsync(_two, "Vigia");
        await _one.OnTheTickAsync(() =>
        {
            ps.Groups.Add(PermGroup.OperatorGroup);
            ph.Groups.Add(Guid.NewGuid());
        });
        await _two.OnTheTickAsync(() =>
        {
            pw.Groups.Add(PermGroup.OperatorGroup);
            pw.ToggleWatching().Should().NotBeNull();
        });
        await TestServer.WaitUntilAsync(async () => await _realm.ExistsAsync(FriendsManager.KeyOf("Vigia")) == 0, "Vigia is shown offline", ct);

        // no prism for the item he names, and no text about it: as for a name that is not there
        foreach (var (bot, name) in new[] { (a, "Ana"), (helper, "Ajuda") })
        {
            await WhisperAsync(bot, "Vigia", Link);
            Is(await NextAsync(hidden), WhisperType.CHAT, name, Link);
            Is(await NextAsync(bot), WhisperType.UNKNOWN_RECIPIENT, "Vigia", "");
            await WhisperAsync(bot, "Ninguem", Link);
            Is(await NextAsync(bot), WhisperType.UNKNOWN_RECIPIENT, "Ninguem", "");
        }

        // a key that is still there does not make the player wait longer than for a name without one
        await _realm.SetAsync(FriendsManager.KeyOf("Vigia"), "x:1");
        var asked = System.Diagnostics.Stopwatch.StartNew();
        await WhisperAsync(a, "Vigia", "ainda aí");
        Is(await NextAsync(a), WhisperType.UNKNOWN_RECIPIENT, "Vigia", "");
        asked.Elapsed.Should().BeLessThan(WhisperRelay.AnswerWait);
        Is(await NextAsync(hidden), WhisperType.CHAT, "Ana", "ainda aí");

        await WhisperAsync(staff, "Vigia", "estás aí");
        Is(await NextAsync(hidden), WhisperType.STAFF, "Mestre", "estás aí");
        await staff.SyncAsync(ct);
        All(staff).Should().BeEmpty("his rank knows of him");
        All(hidden).Should().HaveCount(4);
    }

    // docs/design/guild-war-maps.md section 6: only the people on the war's map are closed to him, and nobody there is on another process
    [Fact]
    public async Task WhoWatchesAWar_IsWrittenToAndWritesAcrossChannelsAsync()
    {
        var (a, _) = await EnterAsync(_one, "Ana");
        var (watcher, pw) = await EnterAsync(_two, "Vigia");
        await _two.OnTheTickAsync(() =>
        {
            pw.ArriveToWatchWar(); // as his arrival on a war's copy marks him
            pw.WarWatching.Should().BeTrue();
        });

        await WhisperAsync(a, "Vigia", "como vai");
        Is(await NextAsync(watcher), WhisperType.CHAT, "Ana", "como vai");
        await WhisperAsync(watcher, "Ana", "renhido");
        Is(await NextAsync(a), WhisperType.CHAT, "Vigia", "renhido");

        await a.SyncAsync(TestContext.Current.CancellationToken);
        await watcher.SyncAsync(TestContext.Current.CancellationToken);
        All(a).Should().ContainSingle("no answer beside the line");
        All(watcher).Should().ContainSingle();
    }

    [Fact]
    public async Task AnItemInTheText_TakesAPrism_OnlyWhenItGoesAsync()
    {
        var (a, pa) = await EnterAsync(_one, "Ana");
        var (b, _) = await EnterAsync(_two, "Rui");

        await WhisperAsync(a, "Rui", Link);
        Is(await NextAsync(a), WhisperType.ERROR, "Rui", Texts.Chat.Needed.Format(Language.Pt, "Vidro da Perspicácia"));
        var prisms = await _one.GiveItemAsync(pa, TestServer.Prism, i => i.Count = 2);
        await WhisperAsync(a, "Ninguem", Link);
        Is(await NextAsync(a), WhisperType.UNKNOWN_RECIPIENT, "Ninguem", "");
        prisms.Count.Should().Be(2);

        await WhisperAsync(a, "Rui", Link);
        Is(await NextAsync(b), WhisperType.CHAT, "Ana", Link);
        prisms.Count.Should().Be(1);
    }

    [Fact]
    public async Task HeLeavesBetweenTheQuestionAndTheText_OneAnswer_AndNobodyElseGetsTheTextAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, _) = await EnterAsync(_one, "Ana");
        await _realm.SetAsync(FriendsManager.KeyOf("Viajante"), "x:1");
        var (left, other) = (Guid.NewGuid(), Guid.NewGuid());
        var lines = new System.Collections.Concurrent.ConcurrentQueue<WhisperMessage>();
        var between = _realm.Subscribe();
        between.Register<WhisperMessage>(WhisperMessage.Channel, m =>
        {
            if (m.Step != WhisperStep.Question)
            {
                lines.Enqueue(m);
                return;
            }

            m.Text.Should().BeEmpty("the question carries no text");
            // the channel he leaves and the one he enters both say he is there
            foreach (var core in new[] { left, other })
                _ = _realm.PublishAsync(WhisperAnswer.Channel, new WhisperAnswer { OwnerCore = core, ToCore = m.OwnerCore, Id = m.Id, Name = "Viajante", Level = 20 }).AsTask();
        });
        between.Listen();

        await WhisperAsync(a, "Viajante", "boa viagem");
        await WhisperAsync(a, "Ninguem", "olá");
        Is(await NextAsync(a), WhisperType.UNKNOWN_RECIPIENT, "Viajante", "");
        Is(await NextAsync(a), WhisperType.UNKNOWN_RECIPIENT, "Ninguem", "");
        await a.SyncAsync(ct);

        All(a).Should().HaveCount(2);
        lines.Where(l => l.To == "Viajante").Should().ContainSingle().Which.ToCore.Should().Be(left, "the text is for the one that answered first");
    }

    [Fact]
    public async Task HisBoxTurnedOnBetweenTheQuestionAndTheText_RefusesTheTextAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, _) = await EnterAsync(_one, "Ana");
        var (b, pb) = await EnterAsync(_two, "Rui");
        var answers = new System.Collections.Concurrent.ConcurrentQueue<WhisperReply>();
        var between = _realm.Subscribe();
        between.Register<WhisperAnswer>(WhisperAnswer.Channel, m =>
        {
            answers.Enqueue(m.Reply);
            pb.Player.BlockMode = (byte)BlockMode.Whisper; // on the tick of his server, which answers
        });
        between.Listen();

        await WhisperAsync(a, "Rui", "olá");
        Is(await NextAsync(a), WhisperType.ERROR, "Rui", Texts.Chat.WhisperBlocked.Format(Language.Pt, "Rui"));
        await a.SyncAsync(ct);
        await b.SyncAsync(ct);
        answers.Should().Equal(WhisperReply.Takes, WhisperReply.Refuses);
        All(a).Should().ContainSingle();
        All(b).Should().BeEmpty();
    }

    [Fact]
    public async Task TheNinthWhisperOnTheWay_IsNotSent_AndHeIsToldAtOnceAsync()
    {
        var (a, _) = await EnterAsync(_one, "Ana");
        await _realm.SetAsync(FriendsManager.KeyOf("Calado"), "x:1"); // a key and nobody who answers: each waits

        for (var i = 0; i < 9; i++) await WhisperAsync(a, "Calado", "olá " + i);

        Is(await NextAsync(a), WhisperType.ERROR, "Calado", Texts.Chat.WhisperNotSent.Format(Language.Pt, "Calado"));
        Is(await NextAsync(a), WhisperType.UNKNOWN_RECIPIENT, "Calado", ""); // the first of the eight
    }

    [Fact]
    public async Task OverTheLimitOfHisProcess_TheSenderIsToldAtOnce_AndAWhisperCountsOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await _two.DisposeAsync();
        _two = Server(2, limit: 1);
        await _two.InitializeAsync();
        var (a, _) = await EnterAsync(_one, "Ana");
        var (b, _) = await EnterAsync(_two, "Rui");

        var asked = System.Diagnostics.Stopwatch.StartNew();
        await WhisperAsync(a, "Rui", "um");
        await WhisperAsync(a, "Rui", "dois");

        Is(await NextAsync(b), WhisperType.CHAT, "Ana", "um");
        Is(await NextAsync(a), WhisperType.ERROR, "Rui", Texts.Chat.WhisperNotSent.Format(Language.Pt, "Rui"));
        asked.Elapsed.Should().BeLessThan(WhisperRelay.AnswerWait);
        await b.SyncAsync(ct);
        All(b).Should().ContainSingle();
    }

    [Fact]
    public async Task TheCacheIsAway_TheSenderReadsOneLine_AndTheSameChannelGoesOnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, _) = await EnterAsync(_one, "Ana");
        var (near, _) = await EnterAsync(_one, "Eva");
        var (b, _) = await EnterAsync(_two, "Rui");
        _down = true;

        await WhisperAsync(a, "Rui", "olá");
        Is(await NextAsync(a), WhisperType.ERROR, "Rui", Texts.Chat.WhisperNotSent.Format(Language.Pt, "Rui"));
        await WhisperAsync(a, "Eva", "olá");
        Is(await NextAsync(near), WhisperType.CHAT, "Ana", "olá");

        _down = false;
        await WhisperAsync(a, "Rui", "agora sim");
        Is(await NextAsync(b), WhisperType.CHAT, "Ana", "agora sim");
        await a.SyncAsync(ct);
        All(a).Should().ContainSingle();
    }

    [Fact]
    public async Task WhatAnotherProcessSends_IsCheckedAndCleanedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (b, _) = await EnterAsync(_two, "Rui");
        WhisperMessage From(string? name, string? text, bool staff = false) =>
            new() { OwnerCore = Guid.NewGuid(), Step = WhisperStep.Line, From = name, Kingdom = EEmpire.SHINSOO, Staff = staff, To = "Rui", Text = text };

        foreach (var bad in new[] { From(null, "x"), From("", "x"), From(new string('n', 25), "x"), From("Longe", null), From("Longe", new string('a', ChatManager.MaxLineLength + 1)) })
            await _realm.PublishAsync(WhisperMessage.Channel, bad);
        await _realm.PublishAsync(WhisperMessage.Channel, From("Longe", "fim\n\u0001", staff: true));

        Is(await NextAsync(b), WhisperType.CHAT, "Longe", "fim ");
        await b.SyncAsync(ct);
        All(b).Should().ContainSingle();
    }
}
