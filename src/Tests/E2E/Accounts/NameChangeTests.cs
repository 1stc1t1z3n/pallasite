using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Friends;
using Pallasite.Caching;
using Pallasite.Caching.InMemory;
using Pallasite.Game.Commands;
using Pallasite.Game.Friends;
using Pallasite.Game;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.World.Entities;
using Xunit;
using Client = Pallasite.HeadlessClient.HeadlessClient;

namespace E2E;

/// <summary>A character's new name: the item or the staff marks, the character screen gives it (packets 106 and 107)</summary>
public sealed class NameChangeTests
{
    private const uint Tincture = TestServer.UselessItem;
    private static readonly TimeSpan Timeout = Client.DefaultTimeout;

    private static TestServer Server() => new() { GameSettings = o => o.NameChange.Item = Tincture };

    [Fact]
    public async Task TheItemMarks_TheMarkedDoesNotEnter_AndTheNewNameFollowsTheRulesOfACreateAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server();
        await server.InitializeAsync();
        var (ana, _) = await server.EnterGameAsync("nome1", "Ana", ct);
        var (bia, _) = await server.EnterGameAsync("nome2", "Bia", ct);
        await using var _b = bia;
        var player = (PlayerEntity)server.Player("Ana");
        var id = player.Player.Id;
        await server.GiveItemAsync(player, Tincture);
        await UseAsync(server, ana, player, ct);
        await SaysAsync(ana, Texts.NameChange.Marked.Format(Language.Pt), ct);
        await server.OnTheTickAsync(() => Tinctures(player).Should().Be(0));

        // a second one while the first waits: kept
        await server.GiveItemAsync(player, Tincture);
        await UseAsync(server, ana, player, ct);
        await SaysAsync(ana, Texts.NameChange.Waiting.Format(Language.Pt), ct);
        await server.OnTheTickAsync(() => Tinctures(player).Should().Be(1));
        await ana.DisposeAsync();

        // marked: it does not enter the game
        await using (var again = await ScreenAsync(server, "nome1", ct))
        {
            again.Characters.CharacterList[0].NameChange.Should().Be(ENameChangeStatus.ENABLED);
            await again.SendAsync(new SelectCharacter { Slot = 0 }, ct);
            await TestServer.WaitUntilAsync(() => Task.FromResult(server.Logs.Any(l => l.Contains("needs a new name", StringComparison.Ordinal))), "refused", ct);
            await server.OnTheTickAsync(() => server.World.GetPlayer("Ana").Should().BeNull());
        }

        await server.WaitForTheSessionToEndAsync("nome1", ct);
        await using (var screen = await ScreenAsync(server, "nome1", ct))
        {
            (await RenameAsync(screen, "a!", ct)).Should().Be(new CreateCharacterFailure { Error = 0 }.Error, "letters and digits only");
            (await RenameAsync(screen, "bIa", ct)).Should().Be((byte)1, "taken, in any case");
            (await RenameAsync(screen, "Nova", ct)).Should().BeNull();
        }

        // the old name stays reserved: nobody creates it
        await server.CreateAccountAsync("nome3");
        await using (var third = await ScreenAsync(server, "nome3", ct))
        {
            var create = () => third.CreateOrSelectCharacterAsync("ana", EPlayerClassGendered.SURA_MALE, ct);
            await create.Should().ThrowAsync<InvalidOperationException>().WithMessage("*(error 1)*");
        }

        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var row = await db.PlayerNameChanges.AsNoTracking().SingleAsync(ct);
            (row.PlayerId, row.OldName, row.NewName).Should().Be((id, "Ana", "Nova"));
            (row.ReservedUntil - row.At).Should().Be(TimeSpan.FromDays(15));
        }

        // within the wait the item is refused and kept; after it, taken
        await server.WaitForTheSessionToEndAsync("nome1", ct);
        var (nova, _) = await server.EnterGameAsync("nome1", "Nova", ct);
        await using var _n = nova;
        player = (PlayerEntity)server.Player("Nova");
        await UseAsync(server, nova, player, ct);
        await SaysAsync(nova, Texts.NameChange.TooSoon.Format(Language.Pt, 15), ct);
        await server.OnTheTickAsync(() =>
        {
            Tinctures(player).Should().Be(1);
            player.Player.NameChangedAt = DateTime.UtcNow.AddDays(-16);
        });
        await UseAsync(server, nova, player, ct);
        await SaysAsync(nova, Texts.NameChange.Marked.Format(Language.Pt), ct);
    }

    [Fact]
    public async Task TheStaffMarks_TwoAskTheSameName_AndAnOldSessionDoesNotWriteItBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server();
        await server.InitializeAsync();
        var (boss, _) = await server.EnterGameAsync("nome4", "Chefe", ct);
        await using var _c = boss;
        var (um, _) = await server.EnterGameAsync("nome5", "Um", ct);
        var (dois, _) = await server.EnterGameAsync("nome6", "Dois", ct);
        var old = ((PlayerEntity)server.Player("Um")).Player.Clone();
        await um.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("nome5", ct);

        await boss.ChatAsync("/name_change Um", ct);
        await SaysAsync(boss, CommandTexts.NoPermission.Format(Language.Pt), ct);
        await server.OnTheTickAsync(() => server.Player("Chefe").Groups.Add(PermGroup.OperatorGroup));
        await boss.ChatAsync("/name_change Ninguem", ct);
        await SaysAsync(boss, Texts.Gm.TargetNotFound.Format(Language.Pt), ct);
        await boss.ChatAsync("/name_change um", ct); // one who is not in the game
        await SaysAsync(boss, Texts.Gm.NameChangeAsked.Format(Language.Pt, "um"), ct);
        await boss.ChatAsync("/name_change Dois", ct); // one who is
        await SaysAsync(dois, Texts.NameChange.Marked.Format(Language.Pt), ct);
        await dois.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("nome6", ct);

        // a session of before the change that still has something to write
        var queue = server.Services.GetRequiredService<WriteBehindQueue>();
        PlayerSession stale;
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var number = await scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>().BeginSessionAsync(old.Id);
            stale = new PlayerSession(queue);
            stale.Bind(old.Id, number);
        }

        await using var first = await ScreenAsync(server, "nome5", ct);
        await using var second = await ScreenAsync(server, "nome6", ct);
        var answers = await Task.WhenAll(RenameAsync(first, "Gemeos", ct), RenameAsync(second, "Gemeos", ct));
        answers.Should().BeEquivalentTo(new byte?[] { null, 1 }, "one gets the name, the other is told it is taken");

        old.MustChangeName = true;
        var winner = answers[0] is null;
        if (!winner) await RenameAsync(first, "Outro", ct);
        var save = () => queue.SavePlayerCommittedAsync(old, stale);
        await save.Should().ThrowAsync<DeadLetterException>();
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking().SingleAsync(x => x.Id == old.Id, ct);
            (row.Name, row.MustChangeName).Should().Be((winner ? "Gemeos" : "Outro", false));
        }

        stale.Dispose();
    }

    /// <summary>The staff marks him on another process, which cannot tell this one: the item is kept</summary>
    [Fact]
    public async Task AMarkOnlyTheDatabaseHas_KeepsTheItemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server();
        await server.InitializeAsync();
        var (ana, _) = await server.EnterGameAsync("nome10", "Marca", ct);
        await using var _a = ana;
        var player = (PlayerEntity)server.Player("Marca");
        await server.GiveItemAsync(player, Tincture);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>().MarkNameChangeAsync("Marca")).Should().BeTrue();
        }

        await UseAsync(server, ana, player, ct);
        await SaysAsync(ana, Texts.NameChange.Waiting.Format(Language.Pt), ct);
        await server.OnTheTickAsync(() => Tinctures(player).Should().Be(1));
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            (await db.Items.AsNoTracking().CountAsync(x => x.PlayerId == player.Player.Id && x.ItemId == Tincture, ct)).Should().Be(1);
        }

        // the session goes on
        await UseAsync(server, ana, player, ct);
        await SaysAsync(ana, Texts.NameChange.Waiting.Format(Language.Pt), ct);
    }

    /// <summary>Each attempt opens a transaction: a few a minute. More than twice the limit, so that the turn of a window does not matter</summary>
    [Fact]
    public async Task TooManyAttemptsAtANewName_AreRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server();
        await server.InitializeAsync();
        var (ana, _) = await server.EnterGameAsync("nome11", "Teimosa", ct);
        await ana.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("nome11", ct);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>().MarkNameChangeAsync("Teimosa")).Should().BeTrue();
        }

        await using var screen = await ScreenAsync(server, "nome11", ct);
        var answers = new List<byte?>();
        for (var i = 0; i < 11; i++) answers.Add(await RenameAsync(screen, "Admin", ct)); // a name that is taken

        answers[0].Should().Be((byte)1);
        answers.Should().Contain((byte)0);
    }

    [Fact]
    public async Task FriendsAreGoneBothWays_AndTheGuildAndThePartnerReadTheNewNameAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server();
        await server.InitializeAsync();
        var (ana, _) = await server.EnterGameAsync("nome7", "Ana", ct);
        var (bia, _) = await server.EnterGameAsync("nome8", "Bia", ct);
        var (a, b) = (((PlayerEntity)server.Player("Ana")).Player.Id, ((PlayerEntity)server.Player("Bia")).Player.Id);
        await ana.DisposeAsync();
        await bia.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("nome7", ct);
        await server.WaitForTheSessionToEndAsync("nome8", ct);

        uint guild;
        await using (var scope = server.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IFriendRepository>().AddAsync(a, b, 100, ct)).Should().BeTrue();
            guild = (await scope.ServiceProvider.GetRequiredService<IGuildManager>().CreateGuildAsync("Nomes", b, ct)).Id;
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.GuildMembers.Add(new GuildMember { GuildId = guild, PlayerId = a, RankPosition = 15 });
            db.Marriages.Add(Marriage.Engage(a, b, DateTime.UtcNow.AddDays(-2)));
            await db.SaveChangesAsync(ct);
            await db.Players.Where(x => x.Id == a).ExecuteUpdateAsync(x => x.SetProperty(p => p.MustChangeName, true).SetProperty(p => p.GuildId, guild), ct);
        }

        var (there, _) = await server.EnterGameAsync("nome8", "Bia", ct);
        await using var _t = there;
        var partner = (PlayerEntity)server.Player("Bia");
        await server.WaitOnTheTickAsync(() => partner.Marriage?.PartnerName == "Ana" && partner.Guild?.Members.Any(m => m.Id == a) == true, "the pair and the guild read", ct);

        await using var screen = await ScreenAsync(server, "nome7", ct);
        (await RenameAsync(screen, "Nova", ct)).Should().BeNull();

        await there.WaitForAsync<MessengerLogout>(m => m.Name == "Ana", Timeout, ct);
        await server.WaitOnTheTickAsync(() => partner.Marriage?.PartnerName == "Nova" && partner.Guild!.Members.Any(m => m.Id == a && m.Name == "Nova"),
            "the new name with the partner and in the guild", ct);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var friends = scope.ServiceProvider.GetRequiredService<IFriendRepository>();
            (await friends.GetAsync(a, ct)).Should().BeEmpty();
            (await friends.GetAsync(b, ct)).Should().BeEmpty();
        }
    }

    /// <summary>The other channel has its own database here: it has a friendship with the number of the renamed one in memory</summary>
    [Fact]
    public async Task TheFriendsListInMemoryOfAnotherProcess_LosesTheOldNameAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var realm = new InMemoryRedisStore();
        await using var one = Channel("1", realm);
        await using var two = Channel("2", realm);
        await one.InitializeAsync();
        await two.InitializeAsync();

        var (ana, _) = await one.EnterGameAsync("nome9", "Ana", ct);
        var id = one.Player("Ana").Player.Id;
        await ana.DisposeAsync();
        await one.WaitForTheSessionToEndAsync("nome9", ct);

        var (same, _) = await two.EnterGameAsync("par1", "Par", ct); // takes the number Ana has on the other one
        var (bia, _) = await two.EnterGameAsync("par2", "Bia", ct);
        two.Player("Par").Player.Id.Should().Be(id);
        var friend = two.Player("Bia").Player.Id;
        await same.DisposeAsync();
        await bia.DisposeAsync();
        await two.WaitForTheSessionToEndAsync("par1", ct);
        await two.WaitForTheSessionToEndAsync("par2", ct);
        await using (var scope = two.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IFriendRepository>().AddAsync(friend, id, 100, ct)).Should().BeTrue();
        }

        var (watcher, _) = await two.EnterGameAsync("par2", "Bia", ct);
        await using var _w = watcher;
        await watcher.WaitForAsync<MessengerList>(null, Timeout, ct);
        await using (var scope = one.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>().MarkNameChangeAsync("Ana")).Should().BeTrue();
        }

        await using var screen = await ScreenAsync(one, "nome9", ct);
        (await RenameAsync(screen, "Nova", ct)).Should().BeNull();
        await watcher.WaitForAsync<MessengerLogout>(m => m.Name == "Ana", Timeout, ct);
    }

    private static TestServer Channel(string channel, IRedisStore realm) => new()
    {
        Configuration = new Dictionary<string, string?>
        {
            ["Hosting:ChannelId"] = channel,
            ["Game:Channels:0:Id"] = "1", ["Game:Channels:0:Name"] = "CH1",
            ["Game:Channels:1:Id"] = "2", ["Game:Channels:1:Name"] = "CH2",
        },
        ReplaceServices = services =>
        {
            services.RemoveAllKeyed<IRedisStore>(CacheStoreType.SHARED);
            services.AddKeyedSingleton<IRedisStore>(CacheStoreType.SHARED, realm);
        },
    };

    private static Task<Client> ScreenAsync(TestServer server, string account, CancellationToken ct) =>
        Client.ConnectAsync(server.Auth, server.Game, account, TestServer.Password, cancellationToken: ct);

    /// <returns>null when the name was taken on; else the error of the refusal</returns>
    private static async Task<byte?> RenameAsync(Client screen, string name, CancellationToken ct)
    {
        await screen.SendAsync(new ChangeNameRequest { Index = 0, Name = name }, ct);
        var answer = await screen.WaitForAsync<object>(p => p is ChangeNameSuccess or CreateCharacterFailure, Timeout, ct);
        if (answer is CreateCharacterFailure refused) return refused.Error;
        ((ChangeNameSuccess)answer).Name.Should().Be(name);
        return null;
    }

    private static int Tinctures(PlayerEntity player) => player.Inventory.Items.Where(i => i.ItemId == Tincture).Sum(i => i.Count);

    private static async Task UseAsync(TestServer server, Client bot, PlayerEntity player, CancellationToken ct)
    {
        ItemInstance item = null!;
        await server.OnTheTickAsync(() => item = player.Inventory.Items.First(i => i.ItemId == Tincture));
        await bot.SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = (ushort)item.Position }, ct);
    }

    private static Task<ChatOutcoming> SaysAsync(Client bot, string text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text, Timeout, ct);
}
