using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Game.Guild;
using Pallasite.Game.World.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Shop;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A server where the test monster is the guild manager (the seed has no NPC); founding costs 200000 Yang from level 40</summary>
public sealed class GuildFoundingServer : IAsyncLifetime
{
    public TestServer Server { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Server = new TestServer { GameSettings = o => o.Guild.ManagerNpcs = [TestServer.WildDog] };
        await Server.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await Server.DisposeAsync();
}

/// <summary>
/// Founding and disbanding a guild at the guild manager: the dialogue, the client's name window (GC 82, answered by CG 81),
/// the fee and the guild as one write, the penalties
/// </summary>
public sealed class GuildFoundingTests(GuildFoundingServer fixture) : IClassFixture<GuildFoundingServer>
{
    private const uint Fee = 200_000;
    private TestServer Server => fixture.Server;

    private static string Pt(Text text, params object[] args) => args.Length switch
    {
        0 => text.Format(Language.Pt),
        1 => text.Format(Language.Pt, args[0]),
        _ => text.Format(Language.Pt, args[0], args[1]),
    };

    /// <summary>A bot at level 40 with 500000 Yang next to the guild manager</summary>
    private async Task<(HeadlessClient Bot, IPlayerEntity Player, uint Npc)> ArriveAsync(string name, CancellationToken ct,
        byte level = 40, uint gold = 500_000)
    {
        var (bot, _) = await Server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        var player = Server.Player(name);
        await Server.OnTheTickAsync(() =>
        {
            player.Player.Level = level;
            player.SetPoint(EPoint.GOLD, gold);
        });
        var npc = Server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);
        return (bot, player, npc.Vid);
    }

    private static async Task TalkAsync(HeadlessClient bot, uint npc, CancellationToken ct, params byte[] answers)
    {
        await bot.SendAsync(new ClickNpc { Vid = npc }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        for (var i = 0; i < answers.Length; i++)
        {
            await bot.SendAsync(new QuestAnswer { Answer = answers[i] }, ct);
            if (i < answers.Length - 1)
                await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        }
    }

    private async Task<(bool Clean, string Text)> StateAsync(uint playerId)
    {
        using var scope = Server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var guilds = await db.Guilds.AsNoTracking().Where(x => x.Name == "Recusada").Select(x => x.Id).ToListAsync();
        var members = await db.GuildMembers.AsNoTracking().Where(x => x.PlayerId == playerId).Select(x => x.GuildId).ToListAsync();
        var gold = await db.Players.AsNoTracking().Where(x => x.Id == playerId).Select(x => x.Gold).SingleAsync();
        return (guilds.Count == 0 && members.Count == 0,
            $"guilds named Recusada: [{string.Join(",", guilds)}], member rows of the player: [{string.Join(",", members)}], yang: {gold}");
    }

    private async Task<uint?> DbGoldAsync(uint playerId)
    {
        using var scope = Server.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking()
            .Where(x => x.Id == playerId).Select(x => (uint?)x.Gold).FirstOrDefaultAsync());
    }

    private static async Task NameAsync(HeadlessClient bot, string name, CancellationToken ct) =>
        await bot.SendAsync(new GuildCreateAnswer { Name = name }, ct);

    /// <summary>After "Continuar" the dialogue ends with a page that has no window: an empty window with an OK would hide the interface</summary>
    [Fact]
    public async Task AfterContinue_NoPageWithAWindowComes_OnlyTheNameWindowAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _, npc) = await ArriveAsync("FundaSemJanela", ct);
        await using var _ = bot;

        await TalkAsync(bot, npc, ct, 0, 0); // Fundar, Continuar
        var ending = await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[DONE]", StringComparison.Ordinal) && !s.Source.Contains("[QUESTION", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);

        (ending.Skin, ending.Source).Should().Be((0, "[DONE]"), "no window: it closes the dialogue without showing anything");
    }

    public static TheoryData<string, string, byte, uint, int, int, bool> Conditions => new()
    {
        // case, text, level, yang, withdrawn days, disbanded days, already in a guild
        { "ok", "", 40, 500_000, 0, 0, false },
        { "in-guild", nameof(Texts.Guild.FoundInGuild), 40, 500_000, 0, 0, true },
        { "level", nameof(Texts.Guild.FoundLevel), 39, 500_000, 0, 0, false },
        { "gold", nameof(Texts.Guild.FoundGold), 40, Fee - 1, 0, 0, false },
        { "withdrawn", nameof(Texts.Guild.FoundWithdrawn), 40, 500_000, 1, 0, false },
        { "disbanded", nameof(Texts.Guild.FoundDisbanded), 40, 500_000, 0, 1, false },
    };

    /// <summary>One row for each condition of the original: a refusal says why in the chat and the window never opens</summary>
    [Theory]
    [MemberData(nameof(Conditions))]
    public async Task EachCondition_IsCheckedAtTheDialogue_AndOnlyAGoodPlayerGetsTheNameWindowAsync(
        string row, string text, byte level, uint yang, int withdrawn, int disbanded, bool inGuild)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(text);
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("Cond" + row.Replace("-", "", StringComparison.Ordinal), ct, level, yang);
        await using var _ = bot;
        await Server.OnTheTickAsync(() => player.Player.GuildId = inGuild ? 4_000_000_000u : null);
        using (var scope = Server.Services.CreateScope())
        {
            var now = DateTime.UtcNow;
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(x => x.Id == player.Player.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.GuildWithdrawnAt, withdrawn > 0 ? now : null)
                    .SetProperty(p => p.GuildDisbandedAt, disbanded > 0 ? now : null), ct);
        }

        await TalkAsync(bot, npc, ct, text.Length == 0 ? [0, 0] : [0]); // a refusal comes before the second question
        if (text.Length == 0)
        {
            await bot.WaitForAsync<GuildCreateRequest>(null, HeadlessClient.DefaultTimeout, ct);
            return;
        }

        var expected = text switch
        {
            nameof(Texts.Guild.FoundInGuild) => Pt(Texts.Guild.FoundInGuild),
            nameof(Texts.Guild.FoundLevel) => Pt(Texts.Guild.FoundLevel, 40),
            nameof(Texts.Guild.FoundGold) => Pt(Texts.Guild.FoundGold, Fee),
            nameof(Texts.Guild.FoundWithdrawn) => Pt(Texts.Guild.FoundWithdrawn, 1),
            _ => Pt(Texts.Guild.FoundDisbanded, 1),
        };
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == expected, HeadlessClient.DefaultTimeout, ct);
        player.GetPoint(EPoint.GOLD).Should().Be(yang, "a refusal charges nothing");
    }

    /// <summary>The name window is only for the player the guild manager asked, once; a name that breaks the rules gets no guild</summary>
    [Fact]
    public async Task AnAnswerNobodyAskedFor_OrWithABadName_FoundsNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("Intruso", ct);
        await using var _ = bot;
        await NameAsync(bot, "Intrusos", ct); // no dialogue, no window
        await bot.SyncAsync(ct);
        player.Player.GuildId.Should().BeNull();
        player.GetPoint(EPoint.GOLD).Should().Be(500_000);

        await TalkAsync(bot, npc, ct, 0, 0);
        await bot.WaitForAsync<GuildCreateRequest>(null, HeadlessClient.DefaultTimeout, ct);
        await NameAsync(bot, "a b", ct); // a space
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.FoundNameInvalid, 2, 12), HeadlessClient.DefaultTimeout, ct);
        await NameAsync(bot, "Valido", ct); // the window was answered: a second answer is not asked for
        await bot.SyncAsync(ct);
        player.Player.GuildId.Should().BeNull();
        player.GetPoint(EPoint.GOLD).Should().Be(500_000);
    }

    /// <summary>The answer of the name window is refused while the player trades or has a shop open</summary>
    [Fact]
    public async Task TheNameAnswer_InAShop_IsRefusedWithATextAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("Ocupado", ct);
        await using var _ = bot;
        await TalkAsync(bot, npc, ct, 0, 0);
        await bot.WaitForAsync<GuildCreateRequest>(null, HeadlessClient.DefaultTimeout, ct);
        player.Shop = new EmptyShop();

        await NameAsync(bot, "Ocupados", ct);

        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.FoundBusy), HeadlessClient.DefaultTimeout, ct);
        player.Player.GuildId.Should().BeNull();
        player.GetPoint(EPoint.GOLD).Should().Be(500_000);
        Texts.Guild.FoundBusy.Format(Language.En).Should().Contain("trade");
        player.Shop = null;
    }

    /// <summary>The message of another process can be lost: an action of a player whose row says he left is refused, and he is refreshed</summary>
    [Fact]
    public async Task AGuildAction_OfAMemberWhoseRowSaysOtherwise_IsRefusedAndRefreshedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, _) = await ArriveAsync("Expulso", ct);
        await using var _ = bot;
        player.Player.GuildId = 999_999; // memory still says a guild; the database has none

        await bot.SendAsync(new GuildRankChangePacket { Position = 3, Permission = GuildRankPermissions.ALL }, ct);

        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Player.GuildId is null), "the player was refreshed", ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.NoLongerMember), HeadlessClient.DefaultTimeout, ct);
    }

    /// <summary>The name answer is refused too while the player has a shop of their own open</summary>
    [Fact]
    public async Task TheNameAnswer_WithAPrivateShopOpen_IsRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("Lojista", ct);
        await using var _ = bot;
        await Server.GiveItemAsync(player, TestServer.Sword);
        var sword = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);
        await TalkAsync(bot, npc, ct, 0, 0);
        await bot.WaitForAsync<GuildCreateRequest>(null, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new MyShopBuild
        {
            Sign = "Loja",
            Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = sword.Position, Price = 10 }]
        }, ct);
        await bot.WaitForAsync<ShopSign>(s => s.Sign == "Loja", HeadlessClient.DefaultTimeout, ct);

        await NameAsync(bot, "Lojistas", ct);

        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.FoundBusy), HeadlessClient.DefaultTimeout, ct);
        player.Player.GuildId.Should().BeNull();
        player.GetPoint(EPoint.GOLD).Should().Be(500_000);
    }

    private sealed class EmptyShop : IShop
    {
        public uint Vid { get; set; }
        public string Name { get; set; } = "";
        public IReadOnlyList<Pallasite.API.Core.Models.ShopItem> Items => [];
        public IReadOnlyCollection<IPlayerEntity> Visitors => [];
        public void AddItem(uint itemId, byte count, uint price) { }
        public void Open(IPlayerEntity player, uint npcVid) { }
        public Task BuyAsync(IPlayerEntity player, byte position, byte count) => Task.CompletedTask;
        public Task SellAsync(IPlayerEntity player, byte position, byte count = 0) => Task.CompletedTask;
        public void Close(IPlayerEntity player, bool sendClose = false) { }
    }

    /// <summary>The whole way: found, be seen, invite, disband, wait before founding again</summary>
    [Fact]
    public async Task AFounder_PaysOnce_IsTheLeader_IsSeenByThoseNear_InvitesAnother_AndDisbandsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leaderBot, leader, npc) = await ArriveAsync("Fundador", ct);
        await using var _ = leaderBot;
        var (memberBot, member, _) = await ArriveAsync("Convidado2", ct, gold: 0);
        await using var __ = memberBot;

        await TalkAsync(leaderBot, npc, ct, 0, 0);
        await leaderBot.WaitForAsync<GuildCreateRequest>(null, HeadlessClient.DefaultTimeout, ct);
        await NameAsync(leaderBot, "Gremio", ct);
        await leaderBot.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.Founded, "Gremio"), HeadlessClient.DefaultTimeout, ct);

        // everybody near sees the name; the founder is the leader with the guild window; the yang is taken once
        var seen = await memberBot.WaitForAsync<GuildName>(g => g.Name == "Gremio", HeadlessClient.DefaultTimeout, ct);
        leader.Player.GuildId.Should().Be(seen.Id);
        leader.GetPoint(EPoint.GOLD).Should().Be(500_000 - Fee);
        await TestServer.WaitUntilAsync(async () => await DbGoldAsync(leader.Player.Id) == 500_000 - Fee, "the fee is in the database", ct);
        using (var scope = Server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var members = await db.GuildMembers.AsNoTracking().Where(x => x.GuildId == seen.Id).ToListAsync(ct);
            members.Should().ContainSingle().Which.Should().Match<Pallasite.Game.Persistence.Entities.Guilds.GuildMember>(x =>
                x.PlayerId == leader.Player.Id && x.IsLeader && x.RankPosition == 1);
            (await db.Players.AsNoTracking().SingleAsync(x => x.Id == leader.Player.Id, ct)).GuildId.Should().Be(seen.Id);
        }

        // invites another, who joins
        await leaderBot.SendAsync(new GuildInviteIncoming { InvitedPlayerId = member.Vid }, ct);
        await memberBot.WaitForAsync<GuildInviteOutgoing>(p => p.GuildId == seen.Id, HeadlessClient.DefaultTimeout, ct);
        await memberBot.SendAsync(new GuildInviteResponse { GuildId = seen.Id, WantsToJoin = true }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(member.Player.GuildId == seen.Id), "the invited player joined", ct);

        // the other cannot disband it; the leader does, asked first
        await TalkAsync(memberBot, npc, ct, 1);
        await memberBot.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Guild.DisbandNotLeader), StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        await TalkAsync(leaderBot, npc, ct, 1, 1); // asks, then "Cancel": nothing happens
        await leaderBot.SyncAsync(ct);
        leader.Player.GuildId.Should().Be(seen.Id);
        await TalkAsync(leaderBot, npc, ct, 1, 0);
        await TestServer.WaitUntilAsync(() => Task.FromResult(leader.Player.GuildId is null && member.Player.GuildId is null), "the guild is gone for both", ct);
        await memberBot.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.Disbanded, "Gremio"), HeadlessClient.DefaultTimeout, ct);
        using (var scope = Server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            (await db.Guilds.AnyAsync(x => x.Id == seen.Id, ct)).Should().BeFalse();
            (await db.Players.AsNoTracking().SingleAsync(x => x.Id == leader.Player.Id, ct)).GuildDisbandedAt.Should().NotBeNull();
            (await db.Players.AsNoTracking().SingleAsync(x => x.Id == member.Player.Id, ct)).GuildWithdrawnAt.Should().NotBeNull();
        }

        // the waiting time applies to founding again
        await TalkAsync(leaderBot, npc, ct, 0);
        await leaderBot.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.FoundDisbanded, 1), HeadlessClient.DefaultTimeout, ct);
    }

    /// <summary>A general has the mark, not the guild: neither the manager nor the disbanding itself takes it from him</summary>
    [Fact]
    public async Task AGeneral_CannotDisband_AndTheOwnerStillCanAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ownerBot, owner, npc) = await ArriveAsync("Dono", ct);
        await using var _ = ownerBot;
        var (generalBot, general, _) = await ArriveAsync("Capitao", ct, gold: 0);
        await using var __ = generalBot;
        uint guildId;
        using (var scope = Server.Services.CreateScope())
        {
            var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
            guildId = (await guilds.CreateGuildAsync("Chefia", owner.Player.Id, ct)).Id;
            (await guilds.AddMemberAsync(guildId, general.Player.Id, GuildConstants.DEFAULT_JOIN_RANK, ct)).Should().BeTrue();
            (await guilds.SetLeaderAsync(guildId, general.Player.Id, true, ct)).Should().BeTrue();
        }

        await Server.OnTheTickAsync(async () =>
        {
            await ((PlayerEntity)owner).RefreshGuildAsync();
            await ((PlayerEntity)general).RefreshGuildAsync();
        });

        await TalkAsync(generalBot, npc, ct, 1);
        await generalBot.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Guild.DisbandNotLeader), StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);

        await Server.OnTheTickAsync(() => GuildFounding.DisbandAsync((PlayerEntity)general, ct));
        await generalBot.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.DisbandNotLeader), HeadlessClient.DefaultTimeout, ct);
        general.Player.GuildId.Should().Be(guildId);

        await Server.OnTheTickAsync(() => GuildFounding.DisbandAsync((PlayerEntity)owner, ct));
        await TestServer.WaitUntilAsync(() => Task.FromResult(owner.Player.GuildId is null && general.Player.GuildId is null), "the owner disbanded it", ct);
    }

    /// <summary>Two players ask for the same name (in other case) at once: one guild, one charge, the other is told</summary>
    [Fact]
    public async Task TwoPlayersAskingForTheSameNameAtOnce_OnlyOneGetsTheGuild_AndOnlyOneIsChargedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (botA, playerA, npc) = await ArriveAsync("Corre1", ct);
        await using var _ = botA;
        var (botB, playerB, npcB) = await ArriveAsync("Corre2", ct);
        await using var __ = botB;
        await TalkAsync(botA, npc, ct, 0, 0);
        await TalkAsync(botB, npcB, ct, 0, 0);
        await botA.WaitForAsync<GuildCreateRequest>(null, HeadlessClient.DefaultTimeout, ct);
        await botB.WaitForAsync<GuildCreateRequest>(null, HeadlessClient.DefaultTimeout, ct);

        await Task.WhenAll(NameAsync(botA, "Lobos", ct), NameAsync(botB, "LOBOS", ct));
        await TestServer.WaitUntilAsync(async () =>
        {
            await botA.SyncAsync(ct);
            await botB.SyncAsync(ct);
            return playerA.Player.GuildId is not null || playerB.Player.GuildId is not null;
        }, "one of them got the guild", ct);
        await botA.SyncAsync(ct);
        await botB.SyncAsync(ct);

        var winners = new[] { playerA, playerB }.Where(p => p.Player.GuildId is not null).ToList();
        winners.Should().ContainSingle();
        var loser = winners[0] == playerA ? playerB : playerA;
        loser.GetPoint(EPoint.GOLD).Should().Be(500_000, "the one who lost the name paid nothing");
        winners[0].GetPoint(EPoint.GOLD).Should().Be(500_000 - Fee);
        using var scope = Server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.AsNoTracking().CountAsync(x => x.Name == "Lobos" || x.Name == "LOBOS", ct)).Should().Be(1);
    }

    /// <summary>The database refuses the founder's row: no yang taken, no guild, no name kept</summary>
    [Fact]
    public async Task WhenTheDatabaseRefusesTheFounding_NothingIsPaid_AndThereIsNoGuildAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("Recusado", ct);
        await using var _ = bot;
        await TestServer.WaitUntilAsync(async () => await DbGoldAsync(player.Player.Id) == 500_000, "the starting yang is saved", ct);
        using (var scope = Server.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER refuse_founding BEFORE INSERT ON GuildMembers BEGIN SELECT RAISE(ABORT, 'refused'); END;", ct);
        var queue = Server.Services.GetRequiredService<WriteBehindQueue>();
        queue.RetryBaseDelay = TimeSpan.FromMilliseconds(1); // the five attempts, then the dead letter
        try
        {
            await TalkAsync(bot, npc, ct, 0, 0);
            await bot.WaitForAsync<GuildCreateRequest>(null, HeadlessClient.DefaultTimeout, ct);
            await NameAsync(bot, "Recusada", ct);
            await TestServer.WaitUntilAsync(() => Task.FromResult(Server.World.GetPlayer("Recusado") is null), "the refused session ended", ct);
        }
        finally
        {
            queue.RetryBaseDelay = TimeSpan.FromSeconds(1);
            using var scope = Server.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.ExecuteSqlRawAsync("DROP TRIGGER refuse_founding;", CancellationToken.None);
        }

        try
        {
            await TestServer.WaitUntilAsync(async () => (await StateAsync(player.Player.Id)).Clean, "no guild, no leader", ct);
        }
        catch (TimeoutException)
        {
            // the next failure in CI says which half is left: the guild alone (it was not abandoned), or a member row and the yang (it landed)
            throw new InvalidOperationException("After the refused founding the database still has: " + (await StateAsync(player.Player.Id)).Text);
        }

        (await DbGoldAsync(player.Player.Id)).Should().Be(500_000, "the yang was never taken in the database");
    }
}
