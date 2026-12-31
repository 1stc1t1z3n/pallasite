using AwesomeAssertions;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A stun or a poison on a monster is seen by those in view when it begins and when it ends, and by one who comes into view in the middle</summary>
public sealed class MonsterAffectSignsTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task AStunnedMonster_IsSeenToBegin_ToEnd_AndByOneWhoComesLaterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (first, _) = await server.EnterGameAsync("ms1", "Ms1", ct);
        var (second, _) = await server.EnterGameAsync("ms2", "Ms2", ct);
        await using var _1 = first;
        await using var _2 = second;
        var player = server.Player("Ms1");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await first.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
        await second.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);

        await server.OnTheTickAsync(() => dog.StartStun(TimeSpan.FromSeconds(8)));

        const ulong stun = (ulong)EAffectFlags.STUN;
        foreach (var bot in new[] { first, second })
            await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == dog.Vid && (u.Affects & stun) != 0, Timeout, ct);

        // one who comes into view in the middle of it sees it from the first picture
        var (late, _) = await server.EnterGameAsync("ms3", "Ms3", ct);
        await using var _3 = late;
        var spawn = await late.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
        (spawn.Affects & stun).Should().NotBe(0, "he comes in while it is stunned");

        // and the end of it is told, to all three
        foreach (var bot in new[] { first, second, late })
            await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == dog.Vid && (u.Affects & stun) == 0, TimeSpan.FromSeconds(20), ct);
    }

    [Fact]
    public async Task APoisonedMonster_IsSeenToBeginAndEndAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("mp1", "Mp1", ct);
        await using var _1 = bot;
        var player = server.Player("Mp1");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);

        await server.OnTheTickAsync(() => dog.StartDamageOverTime(Pallasite.API.Game.Types.Combat.EDamageType.POISON, player, 1, 3, TimeSpan.FromSeconds(1)));

        const ulong poison = (ulong)EAffectFlags.POISON;
        await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == dog.Vid && (u.Affects & poison) != 0, Timeout, ct);
        await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == dog.Vid && (u.Affects & poison) == 0, TimeSpan.FromSeconds(20), ct);
    }
}
