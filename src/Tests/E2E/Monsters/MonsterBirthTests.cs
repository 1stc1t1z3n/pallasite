using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The appear effect: told to those in view when a monster or a stone is born, never to one who meets it later</summary>
public sealed class MonsterBirthTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const ulong Mark = (ulong)EAffectFlags.SPAWN;

    [Theory]
    [InlineData(EEntityType.MONSTER)]
    [InlineData(EEntityType.STONE)]
    public async Task ABirth_IsToldAsOne_AndAMeetingIsNotAsync(EEntityType type)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("nasce", "Nasce", ct);
        await using var _1 = first;
        var player = server.Player("Nasce");

        server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!.Type = type; // this server's own row
        var monster = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);

        var born = await first.WaitForAsync<SpawnCharacter>(s => s.Vid == monster.Vid, Timeout, ct);
        born.State.Should().HaveFlag(ESpawnStateFlags.SPAWNING);
        (born.Affects & Mark).Should().NotBe(0);

        var (late, _) = await server.EnterGameAsync("tarde", "Tarde", ct);
        await using var _2 = late;
        var met = await late.WaitForAsync<SpawnCharacter>(s => s.Vid == monster.Vid, Timeout, ct);
        met.State.Should().NotHaveFlag(ESpawnStateFlags.SPAWNING);
        (met.Affects & Mark).Should().NotBe(0, "the mark stays on it: the client plays its end by it");

        // an update keeps the mark
        await server.OnTheTickAsync(() => monster.StartStun(TimeSpan.FromSeconds(3)));
        var update = await first.WaitForAsync<CharacterUpdate>(u => u.Vid == monster.Vid, Timeout, ct);
        (update.Affects & Mark).Should().NotBe(0);
    }
}
