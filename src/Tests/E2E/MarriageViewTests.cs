using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Core.Event;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>CG-10, part M2: the pair of a character who is in the game (docs/design/marriage.md), with two bots</summary>
public sealed class MarriageViewTests(TestServer server) : IClassFixture<TestServer>
{
    private PlayerEntity Pl(string name) => (PlayerEntity)server.Player(name);

    private async Task PairAsync(uint a, uint b, MarriageState state = MarriageState.Engaged)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var row = Marriage.Engage(a, b, DateTime.UtcNow);
        row.State = state;
        db.Marriages.Add(row);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ACharacterWithAPair_HasItsView_TheOnlinePartner_AndTheSameMapAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await server.EnterGameAsync("noiva1", "Noiva1", ct);
        await using var _ = ana;
        var (rui, _) = await server.EnterGameAsync("noivo1", "Noivo1", ct);
        await using var __ = rui;
        var (idAna, idRui) = await server.ReadAsync(() => (Pl("Noiva1").Player.Id, Pl("Noivo1").Player.Id));
        await PairAsync(idAna, idRui);

        // the view is read when a character enters: Ana comes in again
        await ana.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Noiva1") is null), "Noiva1 left", ct);
        var (again, _) = await server.EnterGameAsync("noiva1", "Noiva1", ct);
        await using var ___ = again;
        var marriages = server.Services.GetRequiredService<MarriageService>();
        await TestServer.WaitUntilAsync(() => Task.FromResult(Pl("Noiva1").Marriage is not null), "the view is set", ct);

        var view = Pl("Noiva1").Marriage!;
        (view.PartnerId, view.PartnerName, view.State).Should().Be((idRui, "Noivo1", MarriageState.Engaged));
        marriages.PointsOf(Pl("Noiva1")).Should().Be(50, "engaged today, nothing fought");
        await server.OnTheTickAsync(() =>
        {
            marriages.OnlinePartnerOf(Pl("Noiva1")).Should().BeSameAs(Pl("Noivo1"));
            marriages.OnlinePartnerOf(Pl("Noiva1"))!.Map.Should().BeSameAs(Pl("Noiva1").Map);
        });
        Pl("Noivo1").Marriage.Should().BeNull("Noivo1 entered before the row was there and has not read it");

        // the partner leaves: nobody is found, and nothing of him is held
        await rui.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Noivo1") is null), "Noivo1 left", ct);
        await server.OnTheTickAsync(() => marriages.OnlinePartnerOf(Pl("Noiva1")).Should().BeNull());
    }

    [Fact]
    public async Task WhenThePartnersCharacterIsDeleted_TheOnlineOneLosesTheViewAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // the one who goes stays on the character screen: a character in play cannot be deleted
        await server.CreateAccountAsync("apagada1");
        await using var screen = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "apagada1", TestServer.Password, cancellationToken: ct);
        await screen.SendAsync(new Empire { EmpireId = EEmpire.SHINSOO }, ct);
        await screen.SendAsync(new CreateCharacter { Slot = 0, Name = "Apagada1", Class = EPlayerClassGendered.SURA_MALE }, ct);
        var gone = await screen.WaitForAsync<CreateCharacterSuccess>(null, HeadlessClient.DefaultTimeout, ct);

        var (rui, _) = await server.EnterGameAsync("viuvo2", "Viuvo2", ct);
        await PairAsync(gone.Character.Id, Pl("Viuvo2").Player.Id);
        await rui.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Viuvo2") is null), "Viuvo2 left", ct);
        var (back, _) = await server.EnterGameAsync("viuvo2", "Viuvo2", ct);
        await using var _ = back;
        await TestServer.WaitUntilAsync(() => Task.FromResult(Pl("Viuvo2").Marriage is not null), "the view is set", ct);

        await screen.SendAsync(new DeleteCharacter { Slot = 0, Code = "1234567" }, ct);
        await screen.WaitForAsync<DeleteCharacterSuccess>(null, HeadlessClient.DefaultTimeout, ct);

        // the success goes out after the view went, and the tick check of the service throws for any other thread
        await server.OnTheTickAsync(() => Pl("Viuvo2").Marriage.Should().BeNull());
    }

    private sealed class HookedScopes(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        public int Count;
        public Action? DuringTheFirst;

        public IServiceScope CreateScope()
        {
            if (++Count == 1) DuringTheFirst?.Invoke();
            return inner.CreateScope();
        }
    }

    [Fact]
    public async Task APartnerDeletedWhileThePairIsRead_HasItReadAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await server.EnterGameAsync("leitora1", "Leitora1", ct);
        await using var _ = ana;
        var scopes = new HookedScopes(server.Services.GetRequiredService<IServiceScopeFactory>());
        var marriages = new MarriageService(NullLogger<MarriageService>.Instance, scopes, server.World, TimeProvider.System,
            server.Services.GetRequiredService<IOptions<GameOptions>>(), server.Services.GetRequiredService<EventSystem>(), server.Services);
        scopes.DuringTheFirst = () => marriages.PartnerDeleted(4_000_000);

        var read = Task.CompletedTask;
        await server.OnTheTickAsync(() => read = marriages.EnterAsync(Pl("Leitora1")));
        await read;

        scopes.Count.Should().Be(3, "the pair read, read again, then what a lost ceremony owes him");
    }

    [Fact]
    public async Task ACharacterWithNoPair_HasNoView_AndALeftCharacterLosesItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await server.EnterGameAsync("sozinha1", "Sozinha1", ct);
        await using var _ = ana;
        var (rui, _) = await server.EnterGameAsync("sozinho1", "Sozinho1", ct);
        await using var __ = rui;
        Pl("Sozinha1").Marriage.Should().BeNull();
        var marriages = server.Services.GetRequiredService<MarriageService>();
        marriages.PointsOf(Pl("Sozinha1")).Should().Be(0);

        var player = Pl("Sozinho1");
        await PairAsync(Pl("Sozinha1").Player.Id, player.Player.Id);
        await rui.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Sozinho1") is null), "Sozinho1 left", ct);
        var (back, _) = await server.EnterGameAsync("sozinho1", "Sozinho1", ct);
        await using var ___ = back;
        await TestServer.WaitUntilAsync(() => Task.FromResult(Pl("Sozinho1").Marriage is not null), "the view is set", ct);
        var current = Pl("Sozinho1");
        await back.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Sozinho1") is null), "Sozinho1 left again", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(current.Marriage is null), "the character who left lost his view", ct);
        player.Marriage.Should().BeNull("and the one before him never had it");
    }

    [Fact]
    public async Task ADeletedPartner_LeavesNoView_AndTheAccountIsPairedOnlyWhileTheRowIsThereAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await server.EnterGameAsync("viuva1", "Viuva1", ct);
        await using var _ = ana;
        var (rui, _) = await server.EnterGameAsync("viuvo1", "Viuvo1", ct);
        await using var __ = rui;
        var (idAna, idRui) = await server.ReadAsync(() => (Pl("Viuva1").Player.Id, Pl("Viuvo1").Player.Id));
        var account = Pl("Viuva1").Player.AccountId;
        var marriages = server.Services.GetRequiredService<MarriageService>();
        (await marriages.AccountIsPairedAsync(account, ct)).Should().BeFalse();
        await PairAsync(idAna, idRui, MarriageState.Married);
        (await marriages.AccountIsPairedAsync(account, ct)).Should().BeTrue("a character of the account is married");

        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(x => x.Id == idRui).ExecuteDeleteAsync(ct);

        (await marriages.AccountIsPairedAsync(account, ct)).Should().BeFalse("the pair went with its character");
        await ana.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Viuva1") is null), "Viuva1 left", ct);
        var (again, _) = await server.EnterGameAsync("viuva1", "Viuva1", ct);
        await using var ___ = again;
        await Task.Delay(300, ct);
        Pl("Viuva1").Marriage.Should().BeNull();
    }
}
