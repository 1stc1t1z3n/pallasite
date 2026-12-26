using System.Diagnostics;
using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Getting on and off a horse changes the defence and the attack: the character window gets the points at the same moment</summary>
public sealed class HorsePointsTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task GettingOn_AndGettingOff_SendTheNewPointsToTheRiderAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("hpoint1", "HPoint1", ct);
        await using var _ = bot;
        var p = (PlayerEntity)server.Player("HPoint1");
        long foot = 0, saddle = 0;
        await server.OnTheTickAsync(() =>
        {
            p.GiveHorse(30);
            foot = p.GetPoint(EPoint.DEFENCE_GRADE);
            p.GetOnHorse(anywhere: true);
            saddle = p.GetPoint(EPoint.DEFENCE_GRADE);
        });
        saddle.Should().BeGreaterThan(foot, "the horse's armour counts in the saddle");

        await bot.WaitForAsync<CharacterPoints>(c => c.Points[(int)EPoint.DEFENCE_GRADE] == saddle, Timeout, ct);

        // the points of the entry may still wait in the inbox with the on-foot defence: only what comes after the dismount may answer
        while (bot.TryTake<CharacterPoints>(null, out var old)) { Debug.Assert(old is not null); }
        await Task.Delay(2200, ct); // two seconds between getting on and off
        await server.OnTheTickAsync(() => p.TryGetOffHorse());
        await bot.WaitForAsync<CharacterPoints>(c => c.Points[(int)EPoint.DEFENCE_GRADE] == foot, Timeout, ct);
    }
}
