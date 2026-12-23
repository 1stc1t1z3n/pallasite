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
}
