using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A fire whose giver walks away: on another map it is still his, out of the game it is nobody's (docs/design/combat/damage-split.md)</summary>
public sealed class OrphanBiteTests
{
    private const string Other = "metin2_map_b1";
    private const string Drops = "Group\tDog\n{\n\tMob\t101\n\tType\tdrop\n\t1\t10\t1\t100000000\n}\n"; // the sword, for sure

    private static async Task<TestServer> ServerAsync()
    {
        var server = new TestServer
        {
            GameSettings = o => (o.Portals.WarpSeconds, o.Portals.FightSeconds, o.Pvp.Modes) = (0, 0, true),
            MoreMaps = [$"{Other} 0 0 4 4"],
            MobDrops = Drops,
        };
        await server.InitializeAsync();
        return server;
    }

    private static Task<(int X, int Y)> ElsewhereAsync(TestServer server) => server.ReadAsync(() =>
    {
        var at = ((World)server.Services.GetRequiredService<Pallasite.API.Game.World.IWorld>()).GetMapByName(Other)!.Position;
        return ((int)at.X + 1_000, (int)at.Y + 1_000);
    });

    [Fact]
    public async Task WhoBurnsAMonsterAndLeavesTheGame_OwnsNothingOfItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("brasa", "Brasa", ct);
        var player = (PlayerEntity)server.Player("Brasa");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 300, player.PositionY);
        await server.OnTheTickAsync(() => dog.StartDamageOverTime(EDamageType.FIRE, player, 40, 6, TimeSpan.FromSeconds(1)));
        await bot.DisposeAsync();

        await server.WaitOnTheTickAsync(() => dog.Dead, "the fire killed it", ct);

        await server.OnTheTickAsync(() =>
        {
            var items = ((Map)dog.Map!).Entities.OfType<GroundItem>().ToList();
            items.Should().NotBeEmpty("the drops fall");
            items.Select(i => i.OwnerName).Should().AllSatisfy(owner => owner.Should().BeNull("nobody is there to own them"));
        });
    }

    [Fact]
    public async Task AMonsterKilledByAGoneGiversFire_PaysThePartyThatHurtItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (leader, _) = await server.EnterGameAsync("grupo1", "Grupo1", ct);
        await using var _leader = leader;
        var (member, _) = await server.EnterGameAsync("grupo2", "Grupo2", ct);
        await using var _member = member;
        var (burner, _) = await server.EnterGameAsync("grupo3", "Grupo3", ct);
        var (a, b, c) = ((PlayerEntity)server.Player("Grupo1"), (PlayerEntity)server.Player("Grupo2"), (PlayerEntity)server.Player("Grupo3"));
        await leader.WaitForAsync<SpawnCharacter>(s => s.Vid == b.Vid, TestServer.ConditionTimeout, ct);
        await leader.SendAsync(new PartyInviteRequest { Vid = b.Vid }, ct);
        await member.WaitForAsync<PartyInvite>(p => p.LeaderVid == a.Vid, TestServer.ConditionTimeout, ct);
        await member.SendAsync(new PartyInviteAnswer { LeaderVid = a.Vid, Accept = 1 }, ct);
        await server.WaitOnTheTickAsync(() => b.Party is not null, "in the party", ct);
        var dog = server.SpawnMonster(TestServer.WildDog, a.PositionX + 300, a.PositionY);
        var before = (0u, 0u);
        await server.OnTheTickAsync(() =>
        {
            before = (a.GetPoint(EPoint.EXPERIENCE), b.GetPoint(EPoint.EXPERIENCE));
            dog.Damage(a, EDamageType.NORMAL_RANGE, (int)(dog.Health / 3));
            dog.Damage(b, EDamageType.NORMAL_RANGE, (int)(dog.Health / 3));
            dog.StartDamageOverTime(EDamageType.FIRE, c, (int)dog.MaxHealth / 4, 8, TimeSpan.FromSeconds(1));
        });
        await burner.DisposeAsync();

        await server.WaitOnTheTickAsync(() => dog.Dead, "the fire killed it", ct);

        await server.OnTheTickAsync(() =>
        {
            a.GetPoint(EPoint.EXPERIENCE).Should().BeGreaterThan(before.Item1);
            b.GetPoint(EPoint.EXPERIENCE).Should().BeGreaterThan(before.Item2);
        });
    }

    [Fact]
    public async Task WhoBurnsAMonsterAndGoesToAnotherMap_HasTheKillAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("viagem", "Viagem", ct);
        await using var _bot = bot;
        var player = (PlayerEntity)server.Player("Viagem");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 300, player.PositionY);
        var (x, y) = await ElsewhereAsync(server);
        var experience = 0u;
        await server.OnTheTickAsync(() =>
        {
            experience = player.GetPoint(EPoint.EXPERIENCE);
            dog.StartDamageOverTime(EDamageType.FIRE, player, 30, 6, TimeSpan.FromSeconds(1));
            player.Teleport(x, y);
        });
        await server.FollowWarpAsync("viagem", bot, "Viagem", ct);

        await server.WaitOnTheTickAsync(() => dog.Dead, "the fire killed it", ct);

        await server.OnTheTickAsync(() => server.Player("Viagem").GetPoint(EPoint.EXPERIENCE).Should().BeGreaterThan(experience));
    }

    [Fact]
    public async Task AProtectionTakenAfterTheGift_DoesNotStopIt_WhileTheGiverIsElsewhereAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("marca1", "Marca1", ct);
        await using var _bot = bot;
        var (other, _) = await server.EnterGameAsync("marca2", "Marca2", ct);
        await using var _other = other;
        var (a, b) = ((PlayerEntity)server.Player("Marca1"), (PlayerEntity)server.Player("Marca2"));
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == b.Vid, TestServer.ConditionTimeout, ct);
        var (x, y) = await ElsewhereAsync(server);
        await server.OnTheTickAsync(() =>
        {
            (a.Player.Level, b.Player.Level) = (30, 30);
            a.RefreshPvpMode();
            b.RefreshPvpMode();
            b.Mark(); // anybody may hit him
            b.Health = 100;
            b.StartDamageOverTime(EDamageType.FIRE, a, 200, 4, TimeSpan.FromSeconds(1)).Should().BeTrue();
            a.Teleport(x, y);
            b.Player.Level = 10; // now protected on the map of his kingdom
            b.RefreshPvpMode();
        });
        await server.FollowWarpAsync("marca1", bot, "Marca1", ct);

        await server.WaitOnTheTickAsync(() => b.Dead || !b.IsBurning, "the fire ran out or killed", ct);

        await server.OnTheTickAsync(() => b.Dead.Should().BeTrue());
    }

    [Fact]
    public async Task APoisonOrFireGivenToOneWhoWasProtected_NeverHurtsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync("novato1", "Novato1", ct);
        await using var _bot = bot;
        var (other, _) = await server.EnterGameAsync("novato2", "Novato2", ct);
        await using var _other = other;
        var (a, b) = ((PlayerEntity)server.Player("Novato1"), (PlayerEntity)server.Player("Novato2"));
        await server.OnTheTickAsync(() =>
        {
            (a.Player.Level, b.Player.Level) = (30, 10);
            a.RefreshPvpMode();
            b.RefreshPvpMode();
        });
        await bot.ChatAsync("/pkmode 2", ct);
        await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == a.Vid && u.PvpMode == EPvpMode.FREE, TestServer.ConditionTimeout, ct);

        await server.OnTheTickAsync(() =>
        {
            b.Health = 100;
            b.StartDamageOverTime(EDamageType.FIRE, a, 40, 3, TimeSpan.FromSeconds(1)).Should().BeTrue();
            b.Player.Level = 30; // no longer protected
            b.RefreshPvpMode();
        });
        await server.WaitOnTheTickAsync(() => !b.IsBurning, "the fire ran out", ct);

        await server.OnTheTickAsync(() => (b.Dead, b.Health >= 100).Should().Be((false, true)));
    }

    [Theory]
    [InlineData("fogo", false)]
    [InlineData("duelo", true)]
    public async Task WhoBurnsAPlayerAndGoesToAnotherMap_HasTheKill_ButNotOfADuelHeLeftAsync(string name, bool duel)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ServerAsync();
        var (bot, _) = await server.EnterGameAsync(name + "1", name + "1", ct);
        await using var _bot = bot;
        var (other, _) = await server.EnterGameAsync(name + "2", name + "2", ct);
        await using var _other = other;
        var (a, b) = ((PlayerEntity)server.Player(name + "1"), (PlayerEntity)server.Player(name + "2"));
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == b.Vid, TestServer.ConditionTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            (a.Player.Level, b.Player.Level) = (30, 30);
            a.RefreshPvpMode();
            b.RefreshPvpMode();
        });
        if (duel)
        {
            var pvp = server.Services.GetRequiredService<PvpManager>();
            await server.OnTheTickAsync(() =>
            {
                pvp.Request(a, b);
                pvp.Request(b, a);
            });
        }
        else
        {
            await bot.ChatAsync("/pkmode 2", ct);
            await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == a.Vid && u.PvpMode == EPvpMode.FREE, TestServer.ConditionTimeout, ct);
        }

        var (x, y) = await ElsewhereAsync(server);
        await server.OnTheTickAsync(() =>
        {
            b.Health = 100;
            b.StartDamageOverTime(EDamageType.FIRE, a, 40, 4, TimeSpan.FromSeconds(1)).Should().BeTrue();
            a.Teleport(x, y);
        });
        await server.FollowWarpAsync(name + "1", bot, name + "1", ct);

        await server.WaitOnTheTickAsync(() => b.Dead || !b.IsBurning, "the fire ran out or killed", ct);
        await server.OnTheTickAsync(() =>
        {
            var there = (PlayerEntity)server.Player(name + "1");
            (there.LastFightAt, there.ReviveProtected).Should().Be((null, false), "a tick from another map renews nothing of his");
        });

        await server.OnTheTickAsync(() =>
        {
            b.Dead.Should().Be(!duel);
            if (!duel) b.Slayer.Should().BeSameAs(server.Player(name + "1"), "the kill is his");
        });
    }
}
