using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The Holy Land (CG-13, KW-4): who may hit whom, the falls, standing up, and the logout</summary>
public partial class KingdomWarTests
{
    private static bool CanHit(TestServer server, string attacker, string victim) =>
        server.Services.GetRequiredService<PvpManager>().CanAttack(Of(server, attacker), Of(server, victim), out _);

    /// <summary>The gate of his kingdom opens (the key and the seal are KW-3's tests) and he arrives on the Holy Land</summary>
    private static async Task OnTheLandAsync(TestServer server, EEmpire kingdom, CancellationToken ct, params (HeadlessClient Bot, string Name)[] who)
    {
        await server.WaitOnTheTickAsync(() => War(server).Current!.Grounds.Count == 3, "the grounds", ct);
        await server.OnTheTickAsync(() => War(server).OpenGate(War(server).Current!.Grounds[kingdom]));
        foreach (var (bot, name) in who)
        {
            await server.FollowWarpAsync(name.ToLowerInvariant(), bot, name, ct);
            await server.WaitOnTheTickAsync(() => Of(server, name).Map == War(server).Current!.Land, "on the Holy Land", ct);
        }
    }

    [Fact]
    public async Task OnlyOtherKingdomsHit_AFallStandsUpAtTheStart_AndTheThirdPutsHimOutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await OpenAsync(server, ct);
        await using var red = await EnterAsync(server, "Guerreiro1", ct);
        await using var mate = await EnterAsync(server, "Guerreiro2", ct);
        var yellow = await EnterAsync(server, "Guerreiro3", ct, kingdom: EEmpire.CHUNJO);
        await using var outside = await EnterAsync(server, "Guerreiro4", ct, kingdom: EEmpire.CHUNJO);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, red, "Guerreiro1", npc, ct);
        await GoInAsync(server, mate, "Guerreiro2", npc, ct);
        await GoInAsync(server, yellow, "Guerreiro3", npc, ct);
        await OnTheLandAsync(server, EEmpire.SHINSOO, ct, (red, "Guerreiro1"), (mate, "Guerreiro2"));
        await OnTheLandAsync(server, EEmpire.CHUNJO, ct, (yellow, "Guerreiro3"));

        // nothing before the last gate
        await server.OnTheTickAsync(() => CanHit(server, "Guerreiro1", "Guerreiro3").Should().BeFalse("Jinno's gate is shut"));
        clock.Advance(TimeSpan.FromMinutes(16));
        await server.WaitOnTheTickAsync(() => CanHit(server, "Guerreiro1", "Guerreiro3"), "the fight", ct);
        await server.OnTheTickAsync(() =>
        {
            CanHit(server, "Guerreiro1", "Guerreiro2").Should().BeFalse("one kingdom");
            CanHit(server, "Guerreiro4", "Guerreiro1").Should().BeFalse("who is outside hits nobody of the war");
            CanHit(server, "Guerreiro1", "Guerreiro4").Should().BeFalse();
        });

        // a fall: up at the start with a full life, and nobody may hit him for a while
        await server.OnTheTickAsync(() => Of(server, "Guerreiro3").Die());
        await SaidAsync(yellow, Pt(Texts.KingdomWar.Fallen, 2), ct);
        await server.OnTheTickAsync(() =>
        {
            var fallen = Of(server, "Guerreiro3");
            fallen.Respawn(true);
            fallen.Dead.Should().BeFalse();
            fallen.Map.Should().BeSameAs(War(server).Current!.Land);
            fallen.Health.Should().Be(fallen.GetPoint(EPoint.MAX_HP));
            CanHit(server, "Guerreiro1", "Guerreiro3").Should().BeFalse("just stood up");
            CanHit(server, "Guerreiro3", "Guerreiro1").Should().BeTrue("his own blow is free, and ends the protection");
        });

        // a logout heals nothing and protects nothing
        await server.OnTheTickAsync(() => Of(server, "Guerreiro3").Health = 7);
        await yellow.DisposeAsync();
        var (second, _) = await server.EnterGameAsync("guerreiro3", "Guerreiro3", ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Guerreiro3").Map.Should().BeSameAs(War(server).Current!.Land);
            Of(server, "Guerreiro3").Health.Should().Be(7);
            CanHit(server, "Guerreiro1", "Guerreiro3").Should().BeTrue();
        });

        // logged out fallen: counted already, and up as after a fall
        await server.OnTheTickAsync(() => Of(server, "Guerreiro3").Die());
        await second.DisposeAsync();
        var (third, _) = await server.EnterGameAsync("guerreiro3", "Guerreiro3", ct);
        await using var last = third;
        await server.WaitOnTheTickAsync(() => Of(server, "Guerreiro3").ReviveProtected, "protected", ct);
        await server.OnTheTickAsync(() =>
        {
            var back = Of(server, "Guerreiro3");
            back.Map.Should().BeSameAs(War(server).Current!.Land);
            back.Dead.Should().BeFalse();
            back.Health.Should().Be(back.GetPoint(EPoint.MAX_HP));
            War(server).Current!.Fighters.Values.Single(f => f.Character == back.Player.Id).Falls.Should().Be(2);
            back.Die(); // the third
            back.Restart.HereAllowed.Should().BeFalse();
            back.Respawn(true);
        });
        await SaidAsync(last, Pt(Texts.KingdomWar.OutByFalls, 3), ct);
        await server.FollowWarpAsync("guerreiro3", last, "Guerreiro3", ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Guerreiro3").Map!.Name == TestServer.MapName, "home", ct);
        await AskAsync(last, npc, ct);
        await SaidAsync(last, Pt(Texts.KingdomWar.OutByFalls, 3), ct);
    }

    [Fact]
    public async Task OneFallADeath_NoFireAfterStandingUpOrFromOneWhoLeft_AndOneProtectionARelogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await OpenAsync(server, ct);
        var red = await EnterAsync(server, "Guerreiro1", ct);
        var yellow = await EnterAsync(server, "Guerreiro2", ct, kingdom: EEmpire.CHUNJO);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, red, "Guerreiro1", npc, ct);
        await GoInAsync(server, yellow, "Guerreiro2", npc, ct);
        await OnTheLandAsync(server, EEmpire.SHINSOO, ct, (red, "Guerreiro1"));
        await OnTheLandAsync(server, EEmpire.CHUNJO, ct, (yellow, "Guerreiro2"));

        clock.Advance(TimeSpan.FromMinutes(16)); // the third kingdom is out: the fighting begins
        await server.WaitOnTheTickAsync(() => CanHit(server, "Guerreiro1", "Guerreiro2"), "the fight", ct);
        await server.OnTheTickAsync(() =>
        {
            var (victim, other) = (Of(server, "Guerreiro1"), Of(server, "Guerreiro2"));
            victim.Damage(other, EDamageType.NORMAL, 1_000_000);
            victim.Damage(other, EDamageType.NORMAL, 1_000_000);
            War(server).Current!.Fighters.Values.Single(f => f.Character == victim.Player.Id).Falls.Should().Be(1, "one death is one fall");
            victim.Respawn(true);
            victim.StartDamageOverTime(EDamageType.FIRE, other, 1, 60, TimeSpan.FromSeconds(1)).Should().BeTrue();
        });
        await server.WaitOnTheTickAsync(() => !Of(server, "Guerreiro1").IsBurning, "put out on one who just stood up", ct);
        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").StartBleeding(Of(server, "Guerreiro2"), 1, 60, TimeSpan.FromSeconds(1)).Should().BeTrue());
        await server.WaitOnTheTickAsync(() => !Of(server, "Guerreiro1").IsBleeding, "nor does the bleeding go on", ct);

        await server.OnTheTickAsync(() =>
        {
            Of(server, "Guerreiro1").EndReviveProtection();
            Of(server, "Guerreiro1").StartDamageOverTime(EDamageType.FIRE, Of(server, "Guerreiro2"), 1, 60, TimeSpan.FromSeconds(1)).Should().BeTrue();
        });
        await yellow.DisposeAsync();
        await server.WaitOnTheTickAsync(() => !Of(server, "Guerreiro1").IsBurning, "its source has left", ct);

        // logged out fallen: protected at the login, and not again at the next
        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").Die());
        await red.DisposeAsync();
        var (first, _) = await server.EnterGameAsync("guerreiro1", "Guerreiro1", ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Guerreiro1").ReviveProtected, "protected", ct);
        await first.DisposeAsync();
        var (second, _) = await server.EnterGameAsync("guerreiro1", "Guerreiro1", ct);
        await using var last = second;
        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").ReviveProtected.Should().BeFalse());
        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").ReviveProtected.Should().BeFalse());
    }

    [Fact]
    public async Task APlaceLostAndWonBack_GivesNoFallBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await OpenAsync(server, ct);
        var red = await EnterAsync(server, "Guerreiro1", ct);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, red, "Guerreiro1", npc, ct);
        await server.WaitOnTheTickAsync(() => War(server).Current!.Grounds.Count == 3, "the grounds", ct);

        // on the land with its gate alone open: a fall is counted all the same
        await OnTheLandAsync(server, EEmpire.SHINSOO, ct, (red, "Guerreiro1"));
        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").Die());
        await red.DisposeAsync();
        await server.WaitOnTheTickAsync(() => War(server).Current!.Fighters.Values.Single().AwaySince is not null, "seen away", ct);
        clock.Advance(TimeSpan.FromMinutes(11));
        await server.WaitOnTheTickAsync(() => !War(server).Current!.Fighters.Values.Single().HasPlace, "the place given back", ct);

        // won back: the Administrator takes him to the Holy Land again, with the falls he had used
        var (again, _) = await server.EnterGameAsync("guerreiro1", "Guerreiro1", ct);
        await using var back = again;
        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").Map!.Name.Should().Be(TestServer.MapName));
        await AskAsync(back, npc, ct);
        await server.FollowWarpAsync("guerreiro1", back, "Guerreiro1", ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Guerreiro1").Map == War(server).Current!.Land, "on the Holy Land again", ct);
        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").Die());
        await SaidAsync(back, Pt(Texts.KingdomWar.Fallen, 1), ct);
    }
}
