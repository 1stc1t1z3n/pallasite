using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A player who is dead when another comes into view lies on his screen (the DEAD flag of the spawn), and stands once he is up</summary>
public sealed class DeadPlayerInViewTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task ADeadPlayer_IsSeenDeadByOneWhoComesBackIntoView_AndStandingToANewcomerAfterTheRiseAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (one, _) = await server.EnterGameAsync("dv1", "Dv1", ct);
        var (other, _) = await server.EnterGameAsync("dv2", "Dv2", ct);
        await using var _1 = one;
        await using var _2 = other;
        var dead = (PlayerEntity)server.Player("Dv1");
        var watcher = (PlayerEntity)server.Player("Dv2");
        await other.WaitForAsync<SpawnCharacter>(s => s.Vid == dead.Vid, Timeout, ct);

        await server.OnTheTickAsync(dead.Die);
        await other.WaitForAsync<CharacterDead>(d => d.Vid == dead.Vid, Timeout, ct);

        // he leaves the view and comes back: the picture of the dead one must lie
        var (x, y) = await server.ReadAsync(() => (watcher.PositionX, watcher.PositionY));
        await server.OnTheTickAsync(() => watcher.Move(x + 12_000, y));
        await other.WaitForAsync<RemoveCharacter>(r => r.Vid == dead.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => watcher.Move(x, y));
        var seen = await other.WaitForAsync<SpawnCharacter>(s => s.Vid == dead.Vid, Timeout, ct);
        seen.State.Should().HaveFlag(ESpawnStateFlags.DEAD, "he is dead when he comes into view");

        // up again: a newcomer sees him standing
        await server.OnTheTickAsync(() => dead.Revive(false)); // the one way up all the rises go through (restart, a match round, a floor)
        var (late, _) = await server.EnterGameAsync("dv3", "Dv3", ct);
        await using var _3 = late;
        var later = await late.WaitForAsync<SpawnCharacter>(s => s.Vid == dead.Vid, Timeout, ct);
        later.State.Should().NotHaveFlag(ESpawnStateFlags.DEAD, "he is up");
    }
}
