using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.World.Entities;
using Pallasite.API.Packets;
using Pallasite.Game.Commands;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// Up again on the spot of the death, a player is left alone by the monsters there for Game:Restart:ProtectSeconds (the client
/// shows him faded); his own hit ends it at once
/// </summary>
public sealed class ReviveProtectionTests
{
    [Fact]
    public async Task RestartedHere_TheMonsterNextToHimWaits_UntilHeHitsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Configuration = new Dictionary<string, string?>
            {
                ["Game:Restart:HereSeconds"] = "1", ["Game:Restart:ProtectSeconds"] = "30",
            },
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("renascido", "Renascido", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Renascido");
        await server.OnTheTickAsync(() => new KillCommand().ExecuteAsync(
            new CommandContext<KillCommandOptions>(player, new KillCommandOptions { Player = player.Name })));
        await Task.Delay(1100, ct);

        var proto = server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!;
        proto.AiFlag |= EAiFlags.AGGRESSIVE;
        proto.AggressiveSight = 2000;
        await bot.ChatAsync("/restart_here", ct);
        await bot.WaitForAsync<AffectAdd>(a => (a.Flag & (uint)EAffectFlags.REVIVE_INVISIBLE) != 0, HeadlessClient.DefaultTimeout, ct);
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 300, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);

        await Task.Delay(1000, ct);
        dog.Target.Should().BeNull("protected, 300 away from an aggressive monster");

        await bot.AttackAsync(dog.Vid, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(!player.ReviveProtected), "his hit ends it", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(dog.Target == player), "the dog takes him", ct);
    }
}
