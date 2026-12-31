using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// A character keeps the slot it was created in: a delete moves no other one, so the client's screen and the server agree on every slot
/// for the rest of the session and after a new login. A create takes the slot it asks for; an empty slot is refused
/// </summary>
public sealed class CharacterSlotsTests(TestServer server) : IClassFixture<TestServer>
{
    private const string Code = "1234567"; // the delete code of the test accounts

    private async Task<string[]> NamesAsync(params string[] names)
    {
        using var scope = server.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking()
            .Where(x => names.Contains(x.Name)).Select(x => x.Name).OrderBy(x => x).ToArrayAsync();
    }

    private static async Task<CreateCharacterSuccess> CreateAsync(HeadlessClient bot, byte slot, string name, CancellationToken ct)
    {
        await bot.SendAsync(new CreateCharacter { Slot = slot, Name = name, Class = EPlayerClassGendered.SURA_MALE }, ct);
        return await bot.WaitForAsync<CreateCharacterSuccess>(s => s.Character.Name == name, HeadlessClient.DefaultTimeout, ct);
    }

    private static async Task<HeadlessClient> ThreeAsync(TestServer server, string user, string prefix, CancellationToken ct)
    {
        await server.CreateAccountAsync(user);
        var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, user, TestServer.Password, cancellationToken: ct);
        await bot.SendAsync(new Empire { EmpireId = EEmpire.SHINSOO }, ct);
        for (byte slot = 0; slot < 3; slot++)
        {
            (await CreateAsync(bot, slot, prefix + slot, ct)).Slot.Should().Be(slot);
        }

        return bot;
    }

    [Fact]
    public async Task TheKingdomAskedWithTheFirstCharacter_IsItsOwnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await server.CreateAccountAsync("reino1");
        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "reino1", TestServer.Password, cancellationToken: ct);

        var character = await bot.CreateOrSelectCharacterAsync("Reino1", EPlayerClassGendered.SURA_MALE, EEmpire.JINNO, ct); // not entered: the test server has no map of that kingdom

        using var scope = server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking().SingleAsync(x => x.Id == character.Id, ct))
            .Empire.Should().Be(EEmpire.JINNO);
    }

    [Fact]
    public async Task TheSyncLine_NamesTheBotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("sync1", "Sync1", ct);
        await using var _ = bot;

        await bot.SyncAsync(ct);

        bot.PacketLog.Where(x => x.Sent).Select(x => x.Packet).OfType<ChatIncoming>().Should().ContainSingle().Which.Message.Should().Be("sync sync1 1");
    }

    [Fact]
    public async Task AfterADelete_TheOthersKeepTheirSlots_InTheSameSessionAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bot = await ThreeAsync(server, "vagas1", "Vaga1x", ct);

        await bot.SendAsync(new DeleteCharacter { Slot = 1, Code = Code }, ct);
        (await bot.WaitForAsync<DeleteCharacterSuccess>(s => s.Slot == 1, HeadlessClient.DefaultTimeout, ct)).Slot.Should().Be(1);
        (await NamesAsync("Vaga1x0", "Vaga1x1", "Vaga1x2")).Should().Equal("Vaga1x0", "Vaga1x2");

        // the screen still shows the third in slot 2: deleting slot 2 deletes the third, not another
        await bot.SendAsync(new DeleteCharacter { Slot = 2, Code = Code }, ct);
        await bot.WaitForAsync<DeleteCharacterSuccess>(s => s.Slot == 2, HeadlessClient.DefaultTimeout, ct);
        (await NamesAsync("Vaga1x0", "Vaga1x2")).Should().Equal("Vaga1x0");

        // an empty slot: nothing to delete
        await bot.SendAsync(new DeleteCharacter { Slot = 1, Code = Code }, ct);
        await bot.WaitForAsync<DeleteCharacterFail>(null, HeadlessClient.DefaultTimeout, ct);
        (await NamesAsync("Vaga1x0")).Should().Equal("Vaga1x0");

        // a create takes the slot it asks for, and a slot with a character is refused
        (await CreateAsync(bot, 2, "Vaga1y", ct)).Slot.Should().Be(2);
        await bot.SendAsync(new CreateCharacter { Slot = 0, Name = "Vaga1z", Class = EPlayerClassGendered.SURA_MALE }, ct);
        await bot.WaitForAsync<CreateCharacterFailure>(null, HeadlessClient.DefaultTimeout, ct);
        (await NamesAsync("Vaga1z")).Should().BeEmpty();

        // select the one the screen shows in slot 2
        var id = bot.PacketLog.Select(e => e.Packet).OfType<CreateCharacterSuccess>().Single(s => s.Character.Name == "Vaga1y").Character.Id;
        await bot.SendAsync(new SelectCharacter { Slot = 2 }, ct);
        await SingleSessionTests.WaitUntilCreatedAsync(server, id, ct);
    }

    [Fact]
    public async Task AfterADelete_TheSlotsAreTheSame_AfterANewLoginAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var bot = await ThreeAsync(server, "vagas2", "Vaga2x", ct))
        {
            await bot.SendAsync(new DeleteCharacter { Slot = 1, Code = Code }, ct);
            await bot.WaitForAsync<DeleteCharacterSuccess>(s => s.Slot == 1, HeadlessClient.DefaultTimeout, ct);
        }

        await server.WaitForTheSessionToEndAsync("vagas2", ct);
        await using var again = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "vagas2", TestServer.Password, cancellationToken: ct);
        again.AccountEmpire.Should().Be(EEmpire.SHINSOO);
        var list = again.Characters.CharacterList;
        (list[0].Name, list[1].Id, list[2].Name, list[3].Id).Should().Be(("Vaga2x0", 0u, "Vaga2x2", 0u));

        await again.SendAsync(new DeleteCharacter { Slot = 2, Code = Code }, ct);
        await again.WaitForAsync<DeleteCharacterSuccess>(s => s.Slot == 2, HeadlessClient.DefaultTimeout, ct);
        (await NamesAsync("Vaga2x0", "Vaga2x2")).Should().Equal("Vaga2x0");

        (await CreateAsync(again, 1, "Vaga2y", ct)).Slot.Should().Be(1);
        await again.SendAsync(new SelectCharacter { Slot = 0 }, ct);
        await SingleSessionTests.WaitUntilCreatedAsync(server, list[0].Id, ct);
    }

    /// <summary>A damaged row (a stored look that is no look) is not loaded: the others of the account stay usable and its slot stays taken</summary>
    [Fact]
    public async Task ACharacterWithAStoredLookThatIsNone_IsNotLoaded_AndTheOthersAreUsableAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (await ThreeAsync(server, "vagas5", "Vaga5x", ct))
        {
        }

        await server.WaitForTheSessionToEndAsync("vagas5", ct);
        uint damaged;
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            damaged = (await db.Players.AsNoTracking().SingleAsync(x => x.Name == "Vaga5x1", ct)).Id;
            await db.Players.Where(x => x.Id == damaged).ExecuteUpdateAsync(x => x.SetProperty(p => p.PlayerClass, (byte)200), ct);
        }

        await using var again = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "vagas5", TestServer.Password, cancellationToken: ct);
        var list = again.Characters.CharacterList;
        (list[0].Name, list[1].Id, list[2].Name).Should().Be(("Vaga5x0", 0u, "Vaga5x2"));
        server.Logs.Should().ContainSingle(l => l.Contains($"Character {damaged} is not loaded", StringComparison.Ordinal));

        // its slot is still taken
        await again.SendAsync(new CreateCharacter { Slot = 1, Name = "Vaga5y", Class = EPlayerClassGendered.SURA_MALE }, ct);
        await again.WaitForAsync<CreateCharacterFailure>(null, HeadlessClient.DefaultTimeout, ct);
        (await NamesAsync("Vaga5x1", "Vaga5y")).Should().Equal("Vaga5x1");

        await again.SendAsync(new SelectCharacter { Slot = 2 }, ct);
        await SingleSessionTests.WaitUntilCreatedAsync(server, list[2].Id, ct);
    }

    [Fact]
    public async Task AnAccountWithACharacter_CannotChooseAnotherKingdomAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await server.CreateAccountAsync("vagas4");
        uint id;
        await using (var first = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "vagas4", TestServer.Password, cancellationToken: ct))
        {
            await first.SendAsync(new Empire { EmpireId = EEmpire.SHINSOO }, ct);
            id = (await CreateAsync(first, 0, "Vaga4x", ct)).Character.Id;
        }

        // a new login: the account has its character from the start
        await server.WaitForTheSessionToEndAsync("vagas4", ct);
        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "vagas4", TestServer.Password, cancellationToken: ct);

        await bot.SendAsync(new Empire { EmpireId = EEmpire.JINNO }, ct);
        // answered after the choice, on the same connection: the choice was handled by then
        await bot.SendAsync(new CreateCharacter { Slot = 0, Name = "Vaga4y", Class = EPlayerClassGendered.SURA_MALE }, ct);
        await bot.WaitForAsync<CreateCharacterFailure>(null, HeadlessClient.DefaultTimeout, ct);

        using var scope = server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking().SingleAsync(x => x.Id == id, ct))
            .Empire.Should().Be(EEmpire.SHINSOO);
        (await server.Services.GetRequiredService<Game.Caching.ICachePlayerRepository>().GetPlayerAsync(id))!
            .Empire.Should().Be(EEmpire.SHINSOO);
    }

    [Fact]
    public async Task AFreshAccount_IsAskedItsKingdom_AndACreateWithoutOneIsRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await server.CreateAccountAsync("vagas3");
        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "vagas3", TestServer.Password, cancellationToken: ct);
        bot.AccountEmpire.Should().Be(EEmpire.NEUTRAL, "none chosen: the client opens its choice of a kingdom");

        await bot.SendAsync(new CreateCharacter { Slot = 0, Name = "Vaga3x", Class = EPlayerClassGendered.SURA_MALE }, ct);
        await bot.WaitForAsync<CreateCharacterFailure>(null, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new Empire { EmpireId = EEmpire.NEUTRAL }, ct); // not a kingdom
        await bot.SendAsync(new CreateCharacter { Slot = 1, Name = "Vaga3x", Class = EPlayerClassGendered.SURA_MALE }, ct);
        await bot.WaitForAsync<CreateCharacterFailure>(f => bot.PacketLog.Count(e => e.Packet is CreateCharacterFailure) == 2,
            HeadlessClient.DefaultTimeout, ct);
        (await NamesAsync("Vaga3x")).Should().BeEmpty();

        await bot.SendAsync(new Empire { EmpireId = EEmpire.CHUNJO }, ct);
        var created = await CreateAsync(bot, 3, "Vaga3x", ct);
        (created.Slot, created.Character.Name).Should().Be(((byte)3, "Vaga3x"));
        await bot.SendAsync(new SelectCharacter { Slot = 3 }, ct);
        await SingleSessionTests.WaitUntilCreatedAsync(server, created.Character.Id, ct);
        await bot.EnterGameAsync(ct);
        using var scope = server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking().SingleAsync(x => x.Name == "Vaga3x", ct))
            .Empire.Should().Be(EEmpire.CHUNJO, "the kingdom chosen");
    }

    /// <summary>The two columns of the look: what is shown for the body (the armour worn, else the shape) and the shape chosen</summary>
    private async Task<(uint BodyPart, byte Shape)> SavedLookAsync(uint id, CancellationToken ct)
    {
        using var scope = server.Services.CreateScope();
        var row = await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        return (row.BodyPart, row.Shape);
    }

    [Fact]
    public async Task TheShapeChosenAtTheCreate_IsShownWithoutArmour_AlsoAfterTakingItOff_AndAfterANewLoginAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await server.CreateAccountAsync("forma1");
        uint id;
        await using (var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "forma1", TestServer.Password, cancellationToken: ct))
        {
            await bot.SendAsync(new Empire { EmpireId = EEmpire.SHINSOO }, ct);
            await bot.SendAsync(new CreateCharacter { Slot = 0, Name = "Forma1", Class = EPlayerClassGendered.SURA_MALE, Appearance = 1 }, ct);
            var created = await bot.WaitForAsync<CreateCharacterSuccess>(null, HeadlessClient.DefaultTimeout, ct);
            id = created.Character.Id;
            created.Character.BodyPart.Should().Be(1);
            (await SavedLookAsync(id, ct)).Should().Be((1u, (byte)1));
            await bot.SendAsync(new SelectCharacter { Slot = 0 }, ct);
            await SingleSessionTests.WaitUntilCreatedAsync(server, id, ct);
            await bot.EnterGameAsync(ct);
            var (viewer, _) = await server.EnterGameAsync("forma1v", "Forma1v", ct);
            await using var _ = viewer;
            var player = server.Player("Forma1");
            var seen = await viewer.WaitForAsync<CharacterInfo>(c => c.Vid == player.Vid, HeadlessClient.DefaultTimeout, ct);
            seen.Parts[0].Should().Be(1, "no armour: the shape he chose");
            (await server.ReadAsync(() => player.Player.BodyPart)).Should().Be(1u, "what the first entry keeps for the select");

            // the armour on, then off: the shape again
            await server.GiveItemAsync(player, TestServer.Armour);
            var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Armour, HeadlessClient.DefaultTimeout, ct);
            await bot.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
            var worn = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Armour && i.Position != bag.Position, HeadlessClient.DefaultTimeout, ct);
            await viewer.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.Parts[0] == TestServer.Armour, HeadlessClient.DefaultTimeout, ct);
            await bot.SendAsync(new ItemUse { Window = worn.Window, Position = worn.Position }, ct);
            await viewer.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.Parts[0] == 1, HeadlessClient.DefaultTimeout, ct);
            (await server.ReadAsync(() => player.Player.BodyPart)).Should().Be(1u);
        }

        await server.WaitForTheSessionToEndAsync("forma1", ct);
        (await SavedLookAsync(id, ct)).Should().Be((1u, (byte)1), "the armour was taken off before he left");

        // leaves with the armour on: the list and the row have the armour, and the shape is kept beside it
        await using (var again = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "forma1", TestServer.Password, cancellationToken: ct))
        {
            (again.Characters.CharacterList[0].Id, again.Characters.CharacterList[0].BodyPart).Should().Be((id, (ushort)1));
            await again.SendAsync(new SelectCharacter { Slot = 0 }, ct);
            await SingleSessionTests.WaitUntilCreatedAsync(server, id, ct);
            await again.EnterGameAsync(ct);
            var armour = await server.ReadAsync(() => server.Player("Forma1").Inventory.Items.Single(i => i.ItemId == TestServer.Armour));
            await again.SendAsync(new ItemUse { Window = armour.Window, Position = (ushort)armour.Position }, ct);
            await again.WaitForAsync<CharacterUpdate>(u => u.Parts[0] == TestServer.Armour, HeadlessClient.DefaultTimeout, ct);
        }

        await server.WaitForTheSessionToEndAsync("forma1", ct);
        (await SavedLookAsync(id, ct)).Should().Be(((uint)TestServer.Armour, (byte)1));
        await using var last = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "forma1", TestServer.Password, cancellationToken: ct);
        last.Characters.CharacterList[0].BodyPart.Should().Be((ushort)TestServer.Armour);
        await last.SendAsync(new SelectCharacter { Slot = 0 }, ct);
        await SingleSessionTests.WaitUntilCreatedAsync(server, id, ct);
        await last.EnterGameAsync(ct);
        var (onlooker, _) = await server.EnterGameAsync("forma1w", "Forma1w", ct);
        await using var __ = onlooker;
        var vid = server.Player("Forma1").Vid;
        (await onlooker.WaitForAsync<CharacterInfo>(c => c.Vid == vid, HeadlessClient.DefaultTimeout, ct)).Parts[0].Should().Be((ushort)TestServer.Armour);
    }

    [Fact]
    public async Task BeforeTheFirstCharacter_TheKingdomMayBeChosenAgain_TheLastChoiceCountsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await server.CreateAccountAsync("escolha1");
        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "escolha1", TestServer.Password, cancellationToken: ct);
        await bot.SendAsync(new Empire { EmpireId = EEmpire.SHINSOO }, ct);
        await bot.SendAsync(new Empire { EmpireId = EEmpire.JINNO }, ct); // went back and chose another

        await CreateAsync(bot, 0, "Escolha1", ct);
        using var scope = server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking().SingleAsync(x => x.Name == "Escolha1", ct))
            .Empire.Should().Be(EEmpire.JINNO, "the kingdom he sees");
    }

    [Fact]
    public async Task AfterTheLastCharacterIsDeleted_ACreateNeedsNoNewKingdomAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await server.CreateAccountAsync("ultimo1");
        await using (var first = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "ultimo1", TestServer.Password, cancellationToken: ct))
        {
            await first.SendAsync(new Empire { EmpireId = EEmpire.JINNO }, ct);
            await CreateAsync(first, 0, "Ultimo1", ct);
        }

        // a new login, as after a restart of the server: the choice of the first session is not what is asked
        await server.WaitForTheSessionToEndAsync("ultimo1", ct);
        var account = await AccountIdAsync("Ultimo1");
        await server.Services.GetRequiredService<Pallasite.API.ICacheManager>().Server.DelAsync($"temp:empire-selection:{account}");
        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "ultimo1", TestServer.Password, cancellationToken: ct);
        bot.AccountEmpire.Should().Be(EEmpire.JINNO);
        await bot.SendAsync(new DeleteCharacter { Slot = 0, Code = Code }, ct);
        await bot.WaitForAsync<DeleteCharacterSuccess>(null, HeadlessClient.DefaultTimeout, ct);

        // the chosen kingdom's key lost: the kept one still counts
        await server.Services.GetRequiredService<Pallasite.API.ICacheManager>().Server.DelAsync($"temp:empire-selection:{account}");
        await bot.SendAsync(new Empire { EmpireId = EEmpire.SHINSOO }, ct); // the kept kingdom is not chosen again
        var again = await CreateAsync(bot, 2, "Ultimo1b", ct);
        again.Slot.Should().Be(2);
        using var scope = server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking().SingleAsync(x => x.Name == "Ultimo1b", ct))
            .Empire.Should().Be(EEmpire.JINNO, "the kingdom of the account");
    }

    [Fact]
    public async Task AnAccountWithMoreCharactersThanPlaces_LogsIn_AndGoesBackToTheSelectAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await server.CreateAccountAsync("muitos1");
        await using (var first = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "muitos1", TestServer.Password, cancellationToken: ct))
        {
            await first.SendAsync(new Empire { EmpireId = EEmpire.SHINSOO }, ct);
            await CreateAsync(first, 0, "Muitos1", ct);
        }

        // from before the slots were kept: the migration numbers every character of the account, past the four places
        await server.WaitForTheSessionToEndAsync("muitos1", ct);
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var one = await db.Players.AsNoTracking().SingleAsync(x => x.Name == "Muitos1", ct);
            one.Id = 0;
            one.Name = "Muitos5";
            one.Slot = 4;
            db.Players.Add(one);
            await db.SaveChangesAsync(ct);
        }

        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "muitos1", TestServer.Password, cancellationToken: ct);
        bot.Characters.CharacterList[0].Name.Should().Be("Muitos1");
        bot.Characters.CharacterList.Skip(1).Should().OnlyContain(c => c.Id == 0, "the fifth has no place");
        await bot.SendAsync(new SelectCharacter { Slot = 0 }, ct);
        await bot.EnterGameAsync(ct);
        await bot.ChatAsync("/phase_select", ct);
        (await bot.WaitForAsync<Characters>(null, TestServer.ConditionTimeout, ct)).CharacterList[0].Name.Should().Be("Muitos1");
    }

    [Fact]
    public async Task TheKeptKingdomLost_TheAccountChoosesAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await server.CreateAccountAsync("perdido1");
        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "perdido1", TestServer.Password, cancellationToken: ct);
        await bot.SendAsync(new Empire { EmpireId = EEmpire.JINNO }, ct);
        await CreateAsync(bot, 0, "Perdido1", ct);
        var account = await AccountIdAsync("Perdido1");
        await bot.SendAsync(new DeleteCharacter { Slot = 0, Code = Code }, ct);
        await bot.WaitForAsync<DeleteCharacterSuccess>(null, HeadlessClient.DefaultTimeout, ct);

        await server.Services.GetRequiredService<Pallasite.API.ICacheManager>().Server.DelAsync($"temp:empire-kept:{account}");
        await bot.SendAsync(new Empire { EmpireId = EEmpire.CHUNJO }, ct);
        await CreateAsync(bot, 1, "Perdido1b", ct);
        using var scope = server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking().SingleAsync(x => x.Name == "Perdido1b", ct))
            .Empire.Should().Be(EEmpire.CHUNJO, "nothing kept: the new choice counts");
    }

    private async Task<Guid> AccountIdAsync(string name)
    {
        using var scope = server.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking()
            .Where(x => x.Name == name).Select(x => x.AccountId).SingleAsync();
    }
}
